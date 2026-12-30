#!/usr/bin/env bash
# Arguments: directory with the #553 Demo project, old feed, new feed.
set -eu
project=$(realpath "$1")
for version in base new; do
    work=$(mktemp -d)
    cp "$project"/Demo.csproj "$work/"
    cp Costs.cs "$work/"
    if [ "$version" = base ]; then source="$2"; baseline=true
    else source="$3"; baseline=false
    fi
    dotnet build "$work"/Demo.csproj -c Release -m:1 --disable-build-servers -p:Baseline="$baseline" \
        -p:NuGetAudit=false -p:RestoreSources="$(realpath "$source")" -p:RestorePackagesPath="$work/packages" >&2
    for trial in 1 2 3; do
        echo "$version $trial"
        DOTNET_TieredCompilation=0 dotnet "$work/bin/Release/net10.0/Demo.dll"
    done
done
