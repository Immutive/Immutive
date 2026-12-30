#!/usr/bin/env bash
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
cache=${1:?Supply a package cache path}
out=${2:?Supply a new output directory}
mkdir -p "$cache"
cache=$(cd "$cache" && pwd)
out=$(realpath -m "$out")
if [[ -e "$out" ]]; then echo "Choose a new output directory" >&2; exit 1; fi
work=$(mktemp -d)
cd "$cache"
for pair in accord/3.8.0 accord.math/3.8.0 accord.statistics/3.8.0 mathnet.numerics/5.0.0 quantalib/1.0.0; do
    file="${pair%/*}.${pair#*/}.nupkg"
    if [[ ! -f "$file" ]]; then
        curl -fsSL "https://api.nuget.org/v3-flatcontainer/$pair/$file" -o "$file"
    fi
done
sha256sum -c "$src/packages.sha256"
mkdir "$work/lib"
for file in accord{,.math,.statistics}.3.8.0.nupkg; do
    unzip -jq "$file" 'lib/netstandard2.0/*.dll' -d "$work/lib"
done
unzip -jq mathnet.numerics.5.0.0.nupkg 'lib/net6.0/*.dll' -d "$work/lib"
unzip -jq quantalib.1.0.0.nupkg 'lib/net8.0/*.dll' -d "$work/lib"
cd "$work"
export HOME="$work" DOTNET_CLI_HOME="$work" DOTNET_GENERATE_ASPNET_CERTIFICATE=false DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
echo '{"sdk":{"version":"10.0.405","rollForward":"disable"}}' > global.json
cp "$src/Peer.cs" .
cp "$src/Peer.csproj.in" Peer.csproj
dotnet build Peer.csproj -c Release --source "$work/lib" -p:UseSharedCompilation=false
mkdir -p "$out"
cp bin/Release/net10.0/*.dll "$out/"
for dll in lib/*.dll; do cmp "$dll" "$out/${dll#lib/}"; done
echo "$out"
mkdir smoke
cd smoke
cp "$src/Smoke.cs.in" Program.cs
cat >Smoke.csproj <<'PROJECT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="$(PeerBin)/*.dll" />
  </ItemGroup>
</Project>
PROJECT
dotnet build Smoke.csproj -c Release --source "$work/lib" -p:PeerBin="$out" -p:UseSharedCompilation=false
dotnet bin/Release/net10.0/Smoke.dll
