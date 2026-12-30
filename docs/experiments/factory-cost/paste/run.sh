#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
python3 prepare.py
dotnet build -c Release -m:1 -p:EnableSourceControlManagerQueries=false "$@"
DOTNET_TieredCompilation=0 dotnet bin/Release/net10.0/Paste.dll | tee obj/run.log
sed -n '/^machines,/,$p' obj/run.log > obj/replay.csv
python3 summarize.py obj/replay.csv
