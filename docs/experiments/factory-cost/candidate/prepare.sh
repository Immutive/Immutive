#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
if (( $# > 1 )) || [[ -n ${1:-} && $1 != --browser ]]; then
  echo "Usage: bash prepare.sh [--browser]" >&2
  exit 2
fi
root=$(git rev-parse --show-toplevel)
before=3442c45ccf1e00c5bd91d6c52c9b7ee181df683b48868d6172a87dbeb559528b
after=7b1716724e6a84bc68202e7bbcb10bc0d446eb50833581c25de1eef086fae900
flags=(-m:1 -c Release -p:EnableSourceControlManagerQueries=false)
for name in before after; do
  version=$before
  if [[ $name == after ]]; then version=$after; fi
  src="obj/$name-source"
  mkdir -p "$src"
  git -C "$root" archive "$version" -- examples/FactorySimulator examples/app.css examples/app.js \
    products/{Immutability,StructuralView,ValueCollections}/{src,Directory.Build.props} \
    products/ValueCollections/Directory.Build.targets design/tokens.css design/immutive.png |
    tar -xf - -C "$src"
  # Use exactly the same assertions with either implementation. The browser omits Checks.cs.
  app="$src/examples/FactorySimulator"
  git -C "$root" show "$after:examples/FactorySimulator/Checks.cs" > "$app/Checks.cs"
  dotnet build "$app/Checks/FactorySimulator.Checks.csproj" "${flags[@]}" -o "obj/$name"
  dotnet "obj/$name/FactorySimulator.Checks.dll"
  if [[ ${1:-} == --browser ]]; then
    dotnet publish "$app/Browser/FactorySimulator.Browser.csproj" "${flags[@]}" -o "obj/$name-site"
  fi
done
