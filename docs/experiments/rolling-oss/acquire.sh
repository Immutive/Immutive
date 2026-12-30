#!/usr/bin/env bash
set -euo pipefail
lab=$(cd "$(dirname "$0")" && pwd)
mkdir "$1"
cd "$1"
while read -r name url; do
    curl -fsSL --retry 2 "$url" -o "$name"
done < "$lab/sources.txt"
sha256sum -c "$lab/sources.sha256"
