#!/usr/bin/env bash
# Run from a checkout with SDK 11.0.101 and .NET 10/11 runtimes.
set -eu
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
build() { dotnet build "$1" -c Release --disable-build-servers -m:1 "${@:2}"; }
python3 fixtures.py
for project in A B Probe; do
    build "$project"
    dotnet "$project/bin/Release/net10.0/$project.dll"
done
python3 - <<'PY'
import json
from pathlib import Path
for name in ['A', 'B']:
    libs = json.loads(Path(f'{name}/bin/Release/net10.0/{name}.deps.json').read_text())['libraries']
    expected = {name, 'Immutive.Invariants'} if name == 'A' else {name}
    assert {key.split('/')[0] for key in libs} == expected, libs
    print(name, sorted(libs))
PY
build Run -p:CountCalls=true -f net10.0
dotnet Run/bin/Release/net10.0/Run.dll --bench results
build Run
for version in 10 11; do
    DOTNET_TieredCompilation=0 dotnet "Run/bin/Release/net$version.0/Run.dll" --bench results
done
python3 build_probe.py > results/build.csv
python3 summarize.py
