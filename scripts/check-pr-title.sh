#!/usr/bin/env bash
# Checks that a pull request title follows Conventional Commits. Merge commits are titled after the PR, so
# PR titles become main's history (and later, release notes).
#
#   ./scripts/check-pr-title.sh "feat(budget): add carry-over"   # check one title
#   ./scripts/check-pr-title.sh --self-test                      # check the rule against known examples
#
# Format: <type>[(<scope>)][!]: <description>
#   type         feat, fix, chore, docs, refactor, test, ci, build, perf or revert
#   scope        optional, lowercase letters, digits and dashes, e.g. (auth), (deps)
#   !            optional, marks a breaking change
#   description  starts right after ": " and doesn't end with a period
set -euo pipefail

pattern='^(feat|fix|chore|docs|refactor|test|ci|build|perf|revert)(\([a-z0-9][a-z0-9-]*\))?!?: [^ ].*[^. ]$'

valid() { [[ "$1" =~ $pattern ]]; }

if [[ "${1:-}" == "--self-test" ]]; then
  good=(
    "feat(auth): expire idle devices (#14, part 3b)"
    "chore: code structure rules, architecture tests and design review (D25)"
    "docs: choose jhonathann.com as the domain"
    "fix(test): ignore types the coverage tool injects on Linux"
    "chore(deps): bump the testing group with 2 updates"
    "feat!: drop the v1 pairing endpoint"
    "fix(budget)!: carry-over starts from the first month"
  )
  bad=(
    "Jhonathann"                                       # no type
    "feat(UI): Added Plus Button UI"                   # scope must be lowercase
    "feat(UI changes to NuevoMovimiento form): Added"  # scope is a word or two, not a sentence
    "Feat: add carry-over"                             # type is lowercase
    "feature: add carry-over"                          # unknown type
    "feat:add carry-over"                              # a space after the colon
    "feat:  add carry-over"                            # only one space
    "feat: "                                           # no description
    "feat: add carry-over."                            # no final period
    "feat (budget): add carry-over"                    # no space before the scope
  )
  failures=0
  for title in "${good[@]}"; do valid "$title" || { echo "should pass: $title"; failures=$((failures + 1)); }; done
  for title in "${bad[@]}"; do ! valid "$title" || { echo "should fail: $title"; failures=$((failures + 1)); }; done
  if ((failures > 0)); then exit 1; fi
  echo "Self-test passed: ${#good[@]} valid and ${#bad[@]} invalid titles classified correctly."
  exit 0
fi

title="${1:-${PR_TITLE:-}}"
if valid "$title"; then
  echo "PR title OK: $title"
  exit 0
fi

cat >&2 <<MESSAGE
PR title doesn't follow Conventional Commits: "$title"
Expected <type>[(<scope>)][!]: <description>, for example "feat(budget): add carry-over".
Types: feat, fix, chore, docs, refactor, test, ci, build, perf, revert. Scope: lowercase, optional.
Edit the PR title; the check runs again on its own.
MESSAGE
exit 1
