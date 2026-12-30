set -eu
# Run from a fresh folder with ./peerbin, ./previous.cs and ValueCollections from the pinned commits.
lab=$(cd "$(dirname "$0")" && pwd)
mkdir run
cp -R peerbin run/lib
cp Immutive.ValueCollections.dll run/lib/
cp "$lab"/*.cs run/
cp "$lab/Run.csproj.in" run/Run.csproj
sed 's/namespace MathNet.Numerics.Statistics;/namespace StandaloneProbe;/' previous.cs > run/Legacy.cs
export DOTNET_PROCESSOR_COUNT=1
dotnet build run -c Release -m:1 --source "$PWD/peerbin"
dll=run/bin/Release/net10.0/Run.dll
for f in run/lib/*.dll; do cmp "$f" "run/bin/Release/net10.0/${f##*/}"; done
export DOTNET_TieredCompilation=0
python3 "$lab/Oracle.py" generate > cases.tsv
dotnet "$dll" limits > run/limits.csv
dotnet "$dll" check cases.tsv > run/actual.tsv
dotnet "$dll" check cases.tsv | cmp - run/actual.tsv
python3 "$lab/Oracle.py" check cases.tsv run/actual.tsv >run/accuracy.csv
python3 "$lab/stress.py" > stress.tsv
dotnet "$dll" check stress.tsv real tick > run/stress.tsv
dotnet "$dll" check stress.tsv real tick | cmp - run/stress.tsv
python3 "$lab/Oracle.py" check stress.tsv run/stress.tsv >run/stress.csv
bash "$lab/measure.sh" run
