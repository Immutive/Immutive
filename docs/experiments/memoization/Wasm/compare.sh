#!/bin/sh
# Use a fresh directory outside the checkout. Only the copy receives the patch.
set -eu
study=$(pwd)
repo=$(git rev-parse --show-toplevel)
scratch=$(mktemp -d)
echo "Using $scratch" >&2
for variant in before after; do
    dest="$scratch/$variant"
    mkdir -p "$dest/examples"
    cp "$repo/examples/app.css" "$repo/examples/app.js" "$dest/examples/"
    git -C "$repo" archive HEAD examples/FactorySimulator design products/StructuralView products/Immutability products/ValueCollections products/StateMachines | tar -x -C "$dest"
    (
        cd "$dest"
        if [ "$variant" = after ]; then git apply "$study/Cases/preview.patch"; fi
        dotnet build examples/FactorySimulator/Browser -c Release -m:1 --disable-build-servers -p:UseSharedCompilation=false >&2
    )
done
python3 Wasm/compare.py "$scratch/before" "$scratch/after"
