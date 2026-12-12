#!/usr/bin/env bash
# Runs the tests with code coverage, builds the coverage report, and fails if coverage
# is below the required minimum. Used by CI and locally (Git Bash on Windows).
#
#   ./scripts/coverage.sh                 # build, test, report  -> coverage/index.html
#   NO_BUILD=1 ./scripts/coverage.sh      # reuse an existing Release build (CI)
#   MIN_LINE=90 ./scripts/coverage.sh     # override a threshold
set -euo pipefail

MIN_LINE="${MIN_LINE:-100}"
MIN_BRANCH="${MIN_BRANCH:-100}"

cd "$(dirname "$0")/.."
rm -rf TestResults coverage

dotnet test --configuration Release ${NO_BUILD:+--no-build} \
  --results-directory TestResults --report-trx \
  --coverage --coverage-output-format cobertura

# Production code only: test projects and generated code (EF migrations, source generators) are excluded.
dotnet tool run reportgenerator -- \
  "-reports:TestResults/*.cobertura.xml" \
  "-targetdir:coverage" \
  "-reporttypes:Html;MarkdownSummaryGithub;TextSummary" \
  "-assemblyfilters:+BudgetManager.*;-*.Tests" \
  "-filefilters:-**/Migrations/*;-**/*.g.cs"

# Reads "Line coverage: 97.5%" / "Branch coverage: 100% (10 of 10)". No branches at all counts as 100.
read_percent() {
  awk -F': ' -v label="$1" '$1 ~ "^ *" label "$" { v = $2; sub(/%.*/, "", v); gsub(",", ".", v); print v }' coverage/Summary.txt
}
line="$(read_percent "Line coverage")"
branch="$(read_percent "Branch coverage")"
[[ "$branch" =~ ^[0-9.]+$ ]] || branch=100

echo "Line coverage: ${line}% (minimum ${MIN_LINE}%)"
echo "Branch coverage: ${branch}% (minimum ${MIN_BRANCH}%)"

if awk -v l="$line" -v b="$branch" -v ml="$MIN_LINE" -v mb="$MIN_BRANCH" 'BEGIN { exit !(l >= ml && b >= mb) }'; then
  echo "Coverage OK."
else
  echo "Coverage is below the minimum. See coverage/index.html for the uncovered lines." >&2
  exit 1
fi
