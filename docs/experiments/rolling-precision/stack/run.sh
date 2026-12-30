#!/usr/bin/env bash
set -euo pipefail
if [[ $# != 1 || ! -f $1 ]]; then
    echo "Usage: bash run.sh path/to/Immutive.RollingStatistics.version.nupkg" >&2
    exit 2
fi
if [[ $(uname -sm) != "Linux x86_64" ]]; then
    echo "This frame model requires Linux x64" >&2
    exit 2
fi

src=$(cd "$(dirname "$0")" && pwd)
pkg=$(realpath "$1")
work=$(mktemp -d /tmp/rolling-stack.XXXXXXXX)
echo "Working directory $work"
cd "$work"
export DOTNET_CLI_HOME=$work/home NUGET_PACKAGES=$work/cache
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
export DOTNET_CLI_USE_MSBUILD_SERVER=0 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1
mkdir lib
dll=Immutive.RollingStatistics.dll
unzip -p "$pkg" "lib/net10.0/$dll" > "lib/$dll"
sha256sum "$pkg" "lib/$dll"
cp "$src/Probe.csproj" "$src/Program.cs" .
echo '<configuration><packageSources><clear/></packageSources></configuration>' > NuGet.Config
dotnet --version
dotnet build Probe.csproj -c Release -m:1 -p:UseSharedCompilation=false -tl:off
out=bin/Release/net10.0
cmp "lib/$dll" "$out/$dll"

latest_patch() {
    dotnet --list-runtimes | awk -v major="$1" \
        '$1=="Microsoft.NETCore.App" && $2 ~ ("^" major "[.]0[.][0-9]+$") {print $2}' |
        sort -V | tail -n 1
}

for runtime in "${RUNTIME10:-$(latest_patch 10)}" "${RUNTIME11:-$(latest_patch 11)}"; do
    if [[ -z $runtime ]]; then
        echo "Install Microsoft.NETCore.App 10.0.x and 11.0.x" >&2
        exit 2
    fi
    log="$work/$runtime.jit"
    DOTNET_TieredCompilation=0 DOTNET_ReadyToRun=0 \
    DOTNET_JitDisasm='Immutive.RollingStatistics.*:* System.UInt128:* System.Int128:*' \
    DOTNET_JitStdOutFile="$log" dotnet --fx-version "$runtime" "$out/Probe.dll" stack
    python3 -B "$src/frames.py" "$log"
    DOTNET_TieredCompilation=0 dotnet --fx-version "$runtime" "$out/Probe.dll" bounds
done
