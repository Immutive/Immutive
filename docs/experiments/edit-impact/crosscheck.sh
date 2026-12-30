#!/usr/bin/env bash
# Optional repeat with #543 after the four main binaries have been measured.
set -eu
export PYTHONDONTWRITEBYTECODE=1 DOTNET_PROCESSOR_COUNT=3 DOTNET_CLI_USE_MSBUILD_SERVER=0
d=${1:?absolute scratch directory}
python3 -B candidate.py "$d"
python3 -Bu build_cases.py "$d" rules suite trace speed --apps configuration > "$d/configuration.rules.log"
grep -E '^(count |case |run |Passed |Application operations)' "$d/configuration.rules.log" > "$d/results/individual.txt"
grep -E '^(count |case |Passed |Application operations)' "$d/configuration.wide.log" | cmp - <(grep -v '^run ' "$d/results/individual.txt")
python3 -B "$d/prev/integrity.py" "$(git rev-parse --show-toplevel)" "$d/candidate"
CONFIG_ONLY=1 taskset -c "${CPU:-3}" python3 -Bu measure.py "$d" original wide narrow rules > "$d/results/individual.csv"
python3 -B report.py "$d/results" "$d/impact.html"
