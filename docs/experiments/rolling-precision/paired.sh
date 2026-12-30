#!/usr/bin/env bash
# Arguments: run.sh output for the first candidate, new nupkg, fresh directory
set -euo pipefail
base=$1/bin/Release/net10.0
mkdir "$3"
cp -r "$base" "$3/b"
unzip -p "$2" lib/net10.0/Immutive.RollingStatistics.dll > "$3/b/Immutive.RollingStatistics.dll"
export DOTNET_TieredCompilation=0 DOTNET_PROCESSOR_COUNT=1
for arm in a b; do head -1 "$1/times.csv" > "$3/$arm.csv"; done
for round in 0 1 2 3; do
    order='a b'
    if ((round%2)); then order='b a'; fi
    for arm in $order; do
        path=$base
        if [[ $arm = b ]]; then path=$3/b; fi
        dotnet "$path/Run.dll" time "$round" >> "$3/$arm.csv"
    done
done
