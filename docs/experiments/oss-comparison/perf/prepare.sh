#!/usr/bin/env bash
set -eu
arm=$1
mkdir -p "obj/$arm"
if (( $# >= 2 )); then cp "$2" "obj/$arm/Umbraco.Core.dll"; fi
if (( $# >= 3 )); then cp "$3" "obj/$arm/Immutive.Invariants.dll"; fi
dotnet build Probe.csproj -c Release -m:1 -p:UseSharedCompilation=false -p:Arm="$arm" \
    -p:BaseIntermediateOutputPath="obj/$arm/build/" -o "bin/$arm"
for dll in "obj/$arm/"*.dll; do cmp "$dll" "bin/$arm/$(basename "$dll")"; done
sha256sum "bin/$arm/"*.dll
dotnet "bin/$arm/Probe.dll" check > "obj/$arm/check.jsonl"
