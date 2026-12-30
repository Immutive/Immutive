#!/usr/bin/env bash
# Run from a full clone containing the pinned research commit. Use a new output directory.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
pkg=$(realpath "$1")
mkdir "$2"
cd "$2"
sha256sum "$pkg" | cut -d' ' -f1 > package.sha256
id=Immutive.RollingStatistics
unzip -p "$pkg" "lib/net10.0/$id.dll" > "$id.dll"
old=9375ae0aa0d1b1cc56bb92cb678229e492d0f8b801edfb642dccf255a0c837a5
for f in Oracle.py stress.py Program.cs; do
    git -C "$here" show "$old:docs/experiments/rolling-numerics/$f" > "$f"
done
python3 "$here/adapt.py"
cat > Run.csproj <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Immutive.RollingStatistics" HintPath="Immutive.RollingStatistics.dll" />
  </ItemGroup>
</Project>
XML
export DOTNET_PROCESSOR_COUNT=1 DOTNET_TieredCompilation=0
dotnet build -c Release -m:1 --source "$PWD"
cmp "$id.dll" "bin/Release/net10.0/$id.dll"
dll=bin/Release/net10.0/Run.dll
python3 Oracle.py generate > cases.tsv
python3 stress.py > stress.tsv
for file in cases stress; do
    dotnet "$dll" check "$file.tsv" > "$file.out"
    DOTNET_EnableHWIntrinsic=0 dotnet "$dll" check "$file.tsv" | cmp - "$file.out"
    python3 Oracle.py check "$file.tsv" "$file.out" > "$file.csv"
    sha256sum "$file.out"
done
echo round,arm,width,pattern,n,mean_ns,p99_ns,max_ns,update_B,create_B,live_B > times.csv
for round in 0 1 2 3; do
    dotnet "$dll" time "$round" >> times.csv
done
python3 "$here/summary.py"
