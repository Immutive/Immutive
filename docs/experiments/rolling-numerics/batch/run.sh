#!/usr/bin/env bash
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
echo "$work" >&2
mkdir "$work/lib"
cp "${1:?Specify the ValueCollections DLL}" "$work/lib/Immutive.ValueCollections.dll"
cp "$src/Program.cs" "$src/../TickWindow.cs" "$work/"
cp "$src/Batch.csproj.in" "$work/Batch.csproj"
cd "$work"
export DOTNET_PROCESSOR_COUNT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
echo '{"sdk":{"version":"10.0.405","rollForward":"disable"}}' >global.json
taskset -c 0 dotnet build Batch.csproj -c Release -m:1 --source "$work/lib" >&2
cmp lib/Immutive.ValueCollections.dll bin/Release/net10.0/Immutive.ValueCollections.dll
sha256sum lib/Immutive.ValueCollections.dll >&2
export DOTNET_TieredCompilation=0
echo 'pass,name,width,stride,updates,snapshots,ns_per_update,allocated_bytes,live_delta_bytes'
for pass in 0 1 2 3; do
    taskset -c 0 dotnet bin/Release/net10.0/Batch.dll "$pass"
done
