#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
dotnet build independent/Probe.csproj -c Release -m:1
for name in before after; do
  cp independent/bin/Release/net10.0/Probe.{dll,deps.json,runtimeconfig.json} "obj/$name/"
  dotnet "obj/$name/Probe.dll" > "obj/$name.txt"
done
cmp obj/before.txt obj/after.txt
wc -c obj/before.txt
