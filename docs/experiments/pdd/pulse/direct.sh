#!/usr/bin/env bash
# From the prepared directory, pass the Immutive checkout path as argument.
set -euo pipefail
translator=$PWD/tools/pal-csharp/b569258c78f65366a5591f75f82b558d6f3f52db/palcs/palcs.dll
trial=$(mktemp -d "$PWD/file-XXXXXXXX")
cp "$1/examples/ConfigurationEditor/Model.cs" "$trial"
cd "$trial"
printf '%s\n' '{"sdk":{"version":"10.0.405","rollForward":"disable"}}' >global.json
export DOTNET_CLI_HOME="$PWD" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
printf '%s\n' 'b39718b87fe5f5a3cd05874c0131782eab4f06e40058cd5283a3eb156439beb2  Model.cs' | sha256sum -c -
echo "$trial/direct.log"
code=0
time dotnet "$translator" -o out --print-ir Model.cs > direct.log 2>&1 || code=$?
echo "palcs exit $code"
head -n 2 direct.log
test "$code" -eq 1
grep -q 'error CS0246' direct.log
