#!/usr/bin/env bash
# Inputs: peer DLL directory, new scratch directory, optional --initial or source directory.
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
peers=$(realpath "$1")
work=$(realpath -m "$2")
mkdir "$work"
mkdir "$work/lib"
cp "$peers"/{Accord,Accord.Math,Accord.Math.Core,MathNet.Numerics}.dll "$work/lib/"
cp "$src"/{Program.cs,Exact.cs,compare.py,probe.py,table.py,stress.py} "$work/"
cp "$src/Vectors.csproj.in" "$work/Vectors.csproj"
flags=()
opts=()
case "${3:-}" in
    "") ;;
    --initial) flags=(-p:DefineConstants=INITIAL); opts=(--initial) ;;
    *) cp -n "$3"/*.cs "$work/"
       flags=(-p:DefineConstants=BINS); opts=(--bins) ;;
esac
cd "$work"
echo '{"sdk":{"version":"10.0.405"}}' > global.json
export PYTHONDONTWRITEBYTECODE=1
taskset -c 4 dotnet build -c Release --source "$work/lib" "${flags[@]}"
export DOTNET_TieredCompilation=0
taskset -c 4 python3 compare.py generate "${opts[@]}" > inputs.tsv
taskset -c 4 dotnet bin/Release/net10.0/Vectors.dll
taskset -c 4 python3 compare.py check "${opts[@]}" > accuracy.csv
cp actual.csv first.csv
cp timing.csv primary.csv
taskset -c 4 dotnet bin/Release/net10.0/Vectors.dll
cmp first.csv actual.csv
mv timing.csv repeat.csv
mv primary.csv timing.csv
taskset -c 4 python3 table.py
