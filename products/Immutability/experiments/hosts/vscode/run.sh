#!/usr/bin/env bash
# Isolated Linux CI only. Run against the independently verified nupkg.
set -euo pipefail
package=$(realpath "${1:?Pass the path of the tested package}")
here=$(cd "$(dirname "$0")" && pwd)
results="${RUNNER_TEMP:-/tmp}/immutability-editor"
mkdir -p "$results"
tmp=$(mktemp -d)
cleanup() {
  local status=$?
  if [[ $status != 0 ]]; then
    find "$results" \( -iname '*csharp*.log' -o -name exthost.log -o -name main.log -o -name renderer.log \) \
      -print -exec tail -n 25 {} \;
  fi
  rm -rf "$tmp"
  exit "$status"
}
trap cleanup EXIT
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
for version in "${IMM_EDITOR_CODE_VERSION:-}" "${IMM_EDITOR_CSHARP_VERSION:-}"; do
  if [[ -n $version && ! $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "Expected a major.minor.patch version" >&2
    exit 1
  fi
done
release=${IMM_EDITOR_CODE_VERSION:-latest}
csharp=ms-dotnettools.csharp${IMM_EDITOR_CSHARP_VERSION:+@$IMM_EDITOR_CSHARP_VERSION}
trace=()
if [[ ${IMM_EDITOR_CLOSED:-} == 1 || ${IMM_EDITOR_TRACE:-} == 1 ]]; then trace=(--log ms-dotnettools.csharp:trace); fi
curl -fsSL --retry 3 --max-time 150 "https://update.code.visualstudio.com/$release/linux-x64/stable" -o "$tmp/code.tgz"
tar -xzf "$tmp/code.tgz" -C "$tmp"
code="$tmp/VSCode-linux-x64/bin/code"
electron="$tmp/VSCode-linux-x64/code"
extensions="$tmp/extensions"
"$code" --version | tee "$results/version.txt"
"$code" --user-data-dir "$tmp/setup" --extensions-dir "$extensions" --install-extension "$csharp" --force
"$code" --user-data-dir "$tmp/setup" --extensions-dir "$extensions" --list-extensions --show-versions | tee "$results/extensions.txt"
(
  cd "$tmp"
  sha256sum code.tgz
  find extensions -name Microsoft.CodeAnalysis.LanguageServer.dll -exec sha256sum {} +
) | tee "$results/host.sha256"

for n in 1 1000; do
  export NUGET_PACKAGES="$tmp/cache-$n" IMM_EDITOR_RESULT="$results/$n.json"
  rm -f "$IMM_EDITOR_RESULT"
  work="$tmp/project-$n"
  profile="$tmp/profile-$n"
  mkdir -p "$profile/User"
  python3 -B "$here/build.py" "$package" "$work" "$n" | tee "$results/build-$n.txt"
  python3 - "$profile/User/settings.json" "$(command -v dotnet)" <<'PY'
import json,os,sys
with open(sys.argv[1],"w") as out:
    settings = {"files.autoSave":"off", "telemetry.telemetryLevel":"off", "extensions.autoUpdate":False,
                "dotnetAcquisitionExtension.existingDotnetPath":[{"extensionId":"ms-dotnettools.csharp","path":sys.argv[2]}]}
    if os.environ.get("IMM_EDITOR_CAPTURE") == "1" and os.path.basename(os.environ["IMM_EDITOR_RESULT"]) == "1.json":
        settings.update({"window.newWindowDimensions":"maximized", "workbench.startupEditor":"none",
                         "editor.fontSize":18, "editor.minimap.enabled":False})
    json.dump(settings, out)
PY
  set +e
  # The CLI wrapper can return before the test host is ready. Wait on Electron.
  # Keep the selected SDK on PATH when launching Electron from a non-login shell.
  VSCODE_CLI=1 timeout --kill-after=10s 300s xvfb-run -a "$electron" --user-data-dir "$profile" --extensions-dir "$extensions" \
    "${trace[@]}" --disable-gpu --no-sandbox --disable-workspace-trust --skip-welcome --skip-release-notes \
    --extensionDevelopmentPath="$here" --extensionTestsPath="$here/test.js" "$work" \
    2>&1 | tee "$results/editor-$n.log"
  status=${PIPESTATUS[0]}
  set -e
  mkdir -p "$results/$n"
  if [[ -d "$profile/logs" ]]; then cp -R "$profile/logs" "$results/$n/"; fi
  if [[ $status != 0 ]]; then exit "$status"; fi
  if [[ ! -s "$IMM_EDITOR_RESULT" ]]; then echo "Editor exited without results for $n" >&2; exit 1; fi
  python3 - "$IMM_EDITOR_RESULT" <<'PY'
import json, os, sys
with open(sys.argv[1]) as f:
    result = json.load(f)
for host, actual in result["versions"].items():
    requested = os.environ.get("IMM_EDITOR_" + host.upper() + "_VERSION")
    if requested and actual != requested:
        raise ValueError(f"{host} loaded {actual} instead of {requested}")
print("Verified", result["versions"], result["summary"])
PY
done
