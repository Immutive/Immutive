#!/usr/bin/env bash
# Requires an initial build including the project references.
set -eu
export DOTNET_CLI_UI_LANGUAGE=en
for version in 10 11; do
    for round in 1 2 3; do
        log="obj/generator-$version-$round.txt"
        dotnet build -c Release -f "net$version.0" --no-restore -m:1 --disable-build-servers \
            -p:BuildProjectReferences=false -p:UseSharedCompilation=false -p:ReportAnalyzer=true \
            -t:Rebuild -v:detailed > "$log"
        printf '%s\n' "net$version.0 round=$round"
        grep -E 'Total generator|[[:space:]]Immutive.StructuralView.Generator.StructureSchemaGenerator' "$log"
        find "obj/Release/net$version.0/generated" -name '*.cs' -printf '%f %s bytes\n' | sort
    done
done
