#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
before=$(realpath "$1")
after=$(realpath "$2")
dotnet build -c Release -m:1 -p:EnableSourceControlManagerQueries=false
export DOTNET_TieredCompilation=0
for label in before after after before; do
  cp "${!label}/FactorySimulator.Checks.dll" bin/Release/net10.0/
  dotnet bin/Release/net10.0/Cost.dll "$label"
done
