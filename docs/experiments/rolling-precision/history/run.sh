#!/usr/bin/env bash
# Arguments: RollingStatistics and ValueCollections nupkg files
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
mkdir "$work/feed"
cp "$1" "$2" "$work/feed/"
cp "$src/Program.cs" "$work"
cp "$src/History.csproj.in" "$work/History.csproj"
cd "$work"
sha256sum feed/*
dotnet restore --source "$work/feed" --packages "$work/cache"
for file in feed/*.nupkg; do
    name=$(basename "$file" | tr '[:upper:]' '[:lower:]')
    cmp "$file" "$(find cache -name "$name")"
done
dotnet run -c Release --no-restore
if dotnet build -c Release --no-restore -p:DefineConstants=MISUSE -p:TreatWarningsAsErrors=false > misuse.log; then
    echo "Unexpected successful build"
    exit 1
fi
python3 - <<'PY'
from pathlib import Path
import re
lines = set(line for line in Path("misuse.log").read_text().splitlines() if ": error " in line)
found = set()
for line in lines:
    match = re.search(r"Program.cs\((\d+),\d+\): error (VC\d+):", line)
    if not match:
        raise SystemExit(line)
    found.add((int(match[1]), match[2]))
if found != {(65, "VC002"), (66, "VC002"), (67, "VC003"), (68, "VC003")}:
    raise SystemExit(str(lines))
print(sorted(found))
PY
