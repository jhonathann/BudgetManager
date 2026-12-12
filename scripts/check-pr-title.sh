#!/usr/bin/env bash
# Checks that a pull request title follows Conventional Commits (D11, D22). Merge commits are titled after
# the PR, so PR titles become main's history (and later, release notes).
#
#   ./scripts/check-pr-title.sh "feat(budget): add carry-over"   # check one title
#   ./scripts/check-pr-title.sh --self-test                      # check the rule against known examples
#
# Format: <type>[(<scope>)][!]: <description>
#   type         one of the types below
#   scope        optional: one lowercase word (letters, digits, dashes), e.g. (auth), (deps)
#   !            optional, marks a breaking change
#   description  one space after ": ", then any text without a final period or trailing space
#   One line, no control characters.
set -euo pipefail

types=(feat fix chore docs refactor test ci build perf revert)
pattern="^($(IFS='|'; echo "${types[*]}"))(\([a-z0-9][a-z0-9-]*\))?!?: [^ ](.*[^. ])?$"

valid() { [[ "$1" != *[[:cntrl:]]* && "$1" =~ $pattern ]]; }

if [[ "${1:-}" == "--self-test" ]]; then
  good=(
    "feat(auth): expire idle devices (#14, part 3b)"
    "chore: code structure rules, architecture tests and design review (D25)"
    "docs: choose a domain"
    "fix(test): ignore types the coverage tool injects on Linux"
    "chore(deps): bump the testing group with 2 updates"
    "chore(deps): bump actions/checkout from 6 to 7"
    "feat(budget): añadir categoría de gastos"
    "revert: feat(auth): expire idle devices (#14, part 3b)"
    "feat!: drop the v1 pairing endpoint"
    "fix(budget)!: carry-over starts from the first month"
    "docs: x"
  )
  bad=(
    "Update stuff"                                     # no type
    'Revert "feat(auth): expire idle devices"'         # GitHub's revert title: retitle as "revert: …"
    "feat(UI): Added Plus Button UI"                   # scope must be lowercase
    "feat(UI changes to the movement form): Added"     # scope is one word, not a sentence
    "Feat: add carry-over"                             # type is lowercase
    "feature: add carry-over"                          # unknown type
    "feat:add carry-over"                              # a space after the colon
    "feat:  add carry-over"                            # only one space
    "feat: "                                           # no description
    "feat: add carry-over."                            # no final period
    "feat (budget): add carry-over"                    # no space before the scope
    $'feat: add\n::warning::injected'                  # one line only
    $'feat: add carry-over\t'                          # no control characters
  )
  failures=0
  for title in "${good[@]}"; do valid "$title" || { printf 'should pass: %q\n' "$title"; failures=$((failures + 1)); }; done
  for title in "${bad[@]}"; do ! valid "$title" || { printf 'should fail: %q\n' "$title"; failures=$((failures + 1)); }; done
  if ((failures > 0)); then exit 1; fi
  echo "Self-test passed: ${#good[@]} valid and ${#bad[@]} invalid titles classified correctly."
  exit 0
fi

title="${1:-${PR_TITLE:-}}"
if valid "$title"; then
  echo "PR title OK."
  exit 0
fi

# Control characters are shown as "?", so nothing in the title can start a line of its own in the log
# (where "::command::" lines are workflow commands).
{
  printf 'PR title does not follow Conventional Commits: "%s"\n' "${title//[[:cntrl:]]/?}"
  echo 'Expected <type>[(<scope>)][!]: <description>, for example "feat(budget): add carry-over".'
  echo "Types: ${types[*]}. Scope: optional, one lowercase word."
  echo 'Description: one space after ": ", no final period. One line.'
  echo 'Reverting? Retitle GitHub'"'"'s "Revert ..." as "revert: <original title>".'
  echo "Edit the PR title; the check runs again on its own."
} >&2
exit 1
