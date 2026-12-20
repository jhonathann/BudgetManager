#!/usr/bin/env bash
# Runs the tests with code coverage, builds the coverage report, and fails if coverage
# is below the required minimum. Used by CI and locally (Git Bash on Windows).
#
#   ./scripts/coverage.sh                 # build, test (the browser tests last, apart), report -> coverage/index.html
#   NO_BUILD=1 ./scripts/coverage.sh      # reuse an existing Release build (CI)
#   MIN_LINE=90 ./scripts/coverage.sh     # override a threshold (percent)
set -euo pipefail

MIN_LINE="${MIN_LINE:-100}"
MIN_BRANCH="${MIN_BRANCH:-100}"

no_build=()
if [[ "${NO_BUILD:-}" == "1" ]]; then
  no_build=(--no-build)
fi

cd "$(dirname "$0")/.."
rm -rf TestResults coverage

# BROWSER_TESTS is cleared, even if the shell exported it: this run lists the browser tests as skipped.
BROWSER_TESTS='' dotnet test --configuration Release "${no_build[@]}" \
  --results-directory TestResults --report-trx \
  --coverage --coverage-output-format cobertura

# The browser tests (D31) run apart, after the others, so nothing competes with the browser for the machine. A
# skipped one fails here, so they can't stop running unnoticed. Their coverage joins the report below.
BROWSER_TESTS=1 dotnet test --configuration Release "${no_build[@]}" \
  --project tests/BudgetManager.Browser.Tests \
  --results-directory TestResults --report-trx \
  --coverage --coverage-output-format cobertura \
  --fail-skips on

# ReportGenerator is a repo-local tool (.config/dotnet-tools.json). Restoring is a no-op when it's installed.
dotnet tool restore > /dev/null

# Production code only: test projects and generated code (EF migrations, source generators) are excluded.
dotnet tool run reportgenerator -- \
  "-reports:TestResults/*.cobertura.xml" \
  "-targetdir:coverage" \
  "-reporttypes:Html;MarkdownSummaryGithub;TextSummary" \
  "-assemblyfilters:+BudgetManager.*;-*.Tests;-BudgetManager.Testing" \
  "-filefilters:-**/Migrations/*;-**/*.g.cs"

# Reads an integer count such as "Covered lines: 20" from the text summary.
# Fails (exit 1) if the line is missing, so a format change can never pass the gate silently.
read_count() {
  local value
  value="$(awk -F': ' -v label="$1" '$1 ~ "^ *" label "$" { v = $2; gsub(/[^0-9]/, "", v); print v }' coverage/Summary.txt)"
  if [[ ! "$value" =~ ^[0-9]+$ ]]; then
    echo "Could not read '$1' from coverage/Summary.txt; the report format may have changed." >&2
    exit 1
  fi
  echo "$value"
}

covered_lines="$(read_count "Covered lines")"
coverable_lines="$(read_count "Coverable lines")"
covered_branches="$(read_count "Covered branches")"
total_branches="$(read_count "Total branches")"

# Passes when covered/total >= minimum%. Nothing to cover (total 0) passes.
meets_minimum() {
  awk -v c="$1" -v t="$2" -v min="$3" 'BEGIN { exit !(t == 0 || c * 100 >= min * t) }'
}

echo "Lines covered:    ${covered_lines}/${coverable_lines} (minimum ${MIN_LINE}%)"
echo "Branches covered: ${covered_branches}/${total_branches} (minimum ${MIN_BRANCH}%)"

if meets_minimum "$covered_lines" "$coverable_lines" "$MIN_LINE" &&
   meets_minimum "$covered_branches" "$total_branches" "$MIN_BRANCH"; then
  echo "Coverage OK."
else
  echo "Coverage is below the minimum. See coverage/index.html for the uncovered lines." >&2
  exit 1
fi
