#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
common=(-c Release -m:1 -p:EnableSourceControlManagerQueries=false -p:UseSharedCompilation=false)
out="$PWD/fixtures/obj"
app=fixtures/Integration.csproj
case "${1:-test}" in
    native)
        dotnet publish "$app" "${common[@]}" --artifacts-path "$out/aot" \
            -r linux-x64 -p:Native=true -p:CppCompilerAndLinker=gcc -o "$out/native"
        "$out/native/Integration"
        ;;
    test)
        for factory in true false; do
            dir="$out/control-$factory"
            dotnet build fixtures/control/Control.csproj "${common[@]}" --artifacts-path "$dir" -p:OnlyFactory="$factory"
            dotnet "$dir/bin/Control/release/Control.dll"
        done
        dotnet build "$app" "${common[@]}" --artifacts-path "$out/out"
        dotnet "$out/out/bin/Integration/release/Integration.dll"
        for probe in SHAPE:INV001 RULE:INV002 BYPASS:INV003 EXPOSE:CS1729; do
            log="$out/${probe%:*}.log"
            if dotnet build "$app" "${common[@]}" --no-restore --artifacts-path "$out/out" \
                "-p:Probe=${probe%:*}" > "$log" 2>&1; then
                echo "Unexpected success $probe" >&2
                exit 1
            fi
            if [[ $(grep -oE 'error [A-Z]+[0-9]+' "$log" | sort -u) != "error ${probe#*:}" ]]; then
                cat "$log" >&2
                exit 1
            fi
            echo "PASS $probe"
        done
        ;;
    *) echo 'check.sh [test|native]' >&2; exit 1 ;;
esac
