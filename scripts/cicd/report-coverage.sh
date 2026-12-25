#!/usr/bin/env bash
#
# Coverage report stage: turn the coverage data from build.sh into reports a person can read.
#
# Run after build.sh. Reads artifacts/ci/coverage.xml (dotnet-coverage XML format) and writes
# artifacts/ci/coverage-report/. On GitHub Actions (GITHUB_STEP_SUMMARY set), it also appends a
# Markdown summary to the job summary, so coverage shows on the workflow run page.
#
# The report covers only the repository's own assemblies (REPORT_ASSEMBLY_FILTERS). Test
# assemblies, third-party packages, and source-generated files (*.g.cs) are left out.
#
# Tools:
#   * ReportGenerator, as "reportgenerator" on PATH, or in ~/.dotnet/tools.
#     To install: dotnet tool install --global dotnet-reportgenerator-globaltool
#
# Settings (environment variables):
#   * REPORT_ASSEMBLY_FILTERS: ReportGenerator -assemblyfilters value.
#     Default: +RedShirt.*;-*Tests.dll
#
# Output (artifacts/ci/coverage-report/):
#   * index.html: browsable HTML report, with per-class pages showing covered source lines.
#   * Cobertura.xml: the same data in Cobertura format, for other coverage tools.
#   * SummaryGithub.md: Markdown summary, the one appended to the GitHub job summary.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

coverage_file="artifacts/ci/coverage.xml"
report_dir="artifacts/ci/coverage-report"
assembly_filters="${REPORT_ASSEMBLY_FILTERS:-+RedShirt.*;-*Tests.dll}"

if [[ ! -s "$coverage_file" ]]; then
  echo "ERROR: $coverage_file is missing or empty. Run build.sh first." >&2
  exit 1
fi

if command -v reportgenerator >/dev/null 2>&1; then
  reportgenerator_cmd="reportgenerator"
elif [[ -x "${HOME}/.dotnet/tools/reportgenerator" ]]; then
  reportgenerator_cmd="${HOME}/.dotnet/tools/reportgenerator"
else
  echo "ERROR: reportgenerator is not installed." >&2
  exit 1
fi

# Start clean, so that pages for classes that no longer exist do not linger in the report.
rm -rf "$report_dir"

echo "==> reportgenerator $coverage_file -> $report_dir"
"$reportgenerator_cmd" \
  "-reports:$coverage_file" \
  "-targetdir:$report_dir" \
  "-reporttypes:Html;Cobertura;MarkdownSummaryGithub" \
  "-assemblyfilters:$assembly_filters" \
  "-filefilters:-*.g.cs" \
  "-verbosity:Warning"

if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
  echo "==> appending coverage summary to the GitHub job summary"
  cat "$report_dir/SummaryGithub.md" >> "$GITHUB_STEP_SUMMARY"
fi

echo "==> coverage report clean"
