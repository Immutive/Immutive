#!/usr/bin/env bash
set -euo pipefail
lab=$(cd "$(dirname "$0")" && pwd)
inputs=$(realpath "$1")
product=$(realpath "$2")
mkdir "$3"
cd "$3"

while read -r name url; do
    cp "$inputs/$name" .
done < "$lab/sources.txt"
sha256sum -c "$lab/sources.sha256"
case "$product" in
    *.nupkg) unzip -p "$product" lib/net10.0/Immutive.RollingStatistics.dll > Immutive.RollingStatistics.dll ;;
    *.dll) cp "$product" Immutive.RollingStatistics.dll ;;
    *) echo "Supply an Immutive.RollingStatistics .nupkg or .dll" >&2; exit 1 ;;
esac
unzip -p mathnet.numerics.5.0.0.nupkg lib/net6.0/MathNet.Numerics.dll > MathNet.Numerics.dll
mkdir results
sha256sum ./*.dll > results/assemblies.sha256
printf '<configuration><packageSources><clear /></packageSources></configuration>\n' > NuGet.Config
python3 "$lab/prepare.py" > results/changes.csv
python3 "$lab/meter.py" > results/meter.csv
sha256sum meter.tsv > results/meter.sha256

for tfm in net11.0 net10.0; do
    sed "s/net10.0/$tfm/g" "$lab/Lab.csproj.in" > src/Lab.csproj
    dotnet build src -c Release -p:DefineConstants=VERIFY -p:UseSharedCompilation=false
    DOTNET_TieredCompilation=0 taskset -c "${CPU:-4}" dotnet src/bin/Release/$tfm/Lab.dll > check-$tfm.txt
    mv values.tsv values-$tfm.tsv
done
python3 "$lab/compare.py" > results/conversion.csv
# Keep additional runtime observations separate from the fixed net10.0 comparison.
for tfm in net11.0 net10.0; do
    sed '/^case,variant/,$d' check-$tfm.txt > results/diagnostics-$tfm.csv
    sed -n '/^case,variant/,$p' check-$tfm.txt > results/energy-$tfm.csv
    test "$(wc -l < results/diagnostics-$tfm.csv)" -eq 11
    test "$(wc -l < results/energy-$tfm.csv)" -eq 13
done

dotnet build src -c Release --no-restore -t:Rebuild -p:UseSharedCompilation=false
DOTNET_TieredCompilation=0 taskset -c "${CPU:-4}" dotnet src/bin/Release/net10.0/Lab.dll > results/times.csv
python3 "$lab/summary.py" results/times.csv > results/summary.csv
