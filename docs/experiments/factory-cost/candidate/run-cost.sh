#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
dotnet build native/CheckCost.csproj -c Release -m:1 >&2
for name in before after; do
  cp native/bin/Release/net10.0/CheckCost.{dll,deps.json,runtimeconfig.json} "obj/$name/"
done
for name in before after after before; do
  (cd "obj/$name" && DOTNET_TieredCompilation=0 dotnet CheckCost.dll) | sed "s/^/$name /"
done
