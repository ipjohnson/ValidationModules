#!/usr/bin/env bash
#
# Runs every test project with coverage collection and merges the results into one report.
# Ported from DependencyModules' scripts/coverage.sh, which is the house pattern.
#
# Outputs (under artifacts/coverage):
#   Summary.txt / SummaryGithub.md  human-readable summaries
#   badge_linecoverage.svg          the badge published to the badges branch by CI
#   Cobertura.xml                   merged report
#   index.html                      browsable HTML report
#
# Usage:
#   scripts/coverage.sh              report only
#   scripts/coverage.sh 70           report and fail below 70% line coverage

set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
THRESHOLD="${1:-0}"
OUT="${REPO_ROOT}/artifacts/coverage"
RAW="${REPO_ROOT}/artifacts/coverage-raw"

rm -rf "${OUT}" "${RAW}"
mkdir -p "${OUT}" "${RAW}"

# Every suite contributes: the integration projects exercise the generator end to end, reaching
# emitter and registration paths the unit tests never drive directly. The solution holds all ten
# test projects, seven of them on net8.0 and net10.0, and Microsoft.Testing.Platform runs them in
# parallel.
echo "==> Testing with coverage"
dotnet test \
    --solution "${REPO_ROOT}/ValidationModules.sln" \
    --configuration Release \
    --coverage \
    --coverage-output-format cobertura \
    --coverage-settings "${REPO_ROOT}/coverage.settings.xml" \
    --results-directory "${RAW}"

if ! command -v reportgenerator >/dev/null 2>&1; then
    echo "==> Installing reportgenerator"
    dotnet tool install --global dotnet-reportgenerator-globaltool >/dev/null
    export PATH="${PATH}:${HOME}/.dotnet/tools"
fi

echo "==> Merging coverage"
# Only the shipping assemblies count. The SutProject fixtures exist to be compiled by the
# generator, and coverage.settings.xml drops them at collection time; the class filters drop
# CSharpAuthor and DependencyModules, which are vendored into the generator assembly as source
# packages rather than being this project's code. SourceGenerator.Impl has no assembly of its
# own — its sources are compiled into ValidationModules.SourceGenerator and are counted there.
reportgenerator \
    "-reports:${RAW}/**/*.cobertura.xml" \
    "-targetdir:${OUT}" \
    "-reporttypes:Html;Cobertura;TextSummary;MarkdownSummaryGithub;Badges" \
    "-title:ValidationModules" \
    "-assemblyfilters:+ValidationModules.Runtime;+ValidationModules.SourceGenerator;+ValidationModules.AspNetCore" \
    "-classfilters:-CSharpAuthor.*;-DependencyModules.*" \
    >/dev/null

cat "${OUT}/Summary.txt"

LINE_RATE="$(python3 - "${OUT}/Cobertura.xml" <<'EOF'
import sys, xml.etree.ElementTree as ET
root = ET.parse(sys.argv[1]).getroot()
print(round(float(root.get('line-rate', 0)) * 100, 1))
EOF
)"

echo
echo "Line coverage: ${LINE_RATE}%"

if [ "${THRESHOLD}" != "0" ]; then
    if python3 -c "import sys; sys.exit(0 if float('${LINE_RATE}') >= float('${THRESHOLD}') else 1)"; then
        echo "Meets the ${THRESHOLD}% threshold."
    else
        echo "FAIL: line coverage ${LINE_RATE}% is below the ${THRESHOLD}% threshold." >&2
        exit 1
    fi
fi
