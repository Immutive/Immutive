#!/usr/bin/env bash
# Empty external scratch path. Run from this directory with Python 3.12 and .NET 10 on PATH.
set -eu
export PYTHONDONTWRITEBYTECODE=1 DOTNET_PROCESSOR_COUNT=3 DOTNET_CLI_USE_MSBUILD_SERVER=0
d=${1:?absolute scratch directory}
src=$(git rev-parse --show-toplevel)
python3 -B setup.py "$d"
python3 -Bu "$d/prev/build.py" "$src" "$d/proof" trace --init > "$d/proof.log"
python3 -Bu "$d/prev/Lab/run.py" "$src" "$d/lab" > "$d/lab.log"
python3 -B bridge.py "$d/trial"
python3 -Bu build_cases.py "$d" original checks > "$d/original.log"
python3 -Bu build_cases.py "$d" original speed > "$d/normal.log"
python3 -Bu build_cases.py "$d" prior speed > "$d/prior.log"
python3 -Bu build_cases.py "$d" wide checks > "$d/checks.log"
for app in factory configuration business
do
    for mode in wide narrow
    do
        REUSE_REFS=1 python3 -Bu build_cases.py "$d" "$mode" suite trace speed --apps "$app" > "$d/$app.$mode.log"
    done
done
python3 -B evidence.py "$d" "$d/results"
taskset -c "${CPU:-3}" python3 -Bu measure.py "$d" > "$d/results/timing.csv"
TRIAL_TIERED=1 taskset -c "${CPU:-3}" python3 -Bu measure.py "$d" wide narrow prior original > "$d/results/tiered.csv"
python3 -B report.py "$d/results" "$d/impact.html"
