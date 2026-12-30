#!/usr/bin/env bash
# Build the same instrumented host for both trials. Only Validation.dll changes.
set -euo pipefail
candidate=$(realpath "${1:?Supply the candidate StructuralView.Validation/Validation.cs}")
shift
cd "$(dirname "$0")"
python3 prepare.py
target=obj/source/products/StructuralView/src/StructuralView.Validation
lib=Immutive.StructuralView.Validation.dll
mkdir -p obj/compare/{before,after}
cp "$target/Validation.cs" obj/compare/base.cs
trap 'cp obj/compare/base.cs "$target/Validation.cs"' EXIT
touch "$target/Validation.cs"
dotnet build Paste.csproj -c Release -m:1 -p:EnableSourceControlManagerQueries=false "$@"
for version in before after; do
  cp -a bin/Release/net10.0/. obj/compare/"$version"/
done
sha256sum "$target/Validation.cs" "$candidate"
cp "$candidate" "$target/Validation.cs"
dotnet build "$target"/StructuralView.Validation.csproj -c Release -m:1 --no-restore --no-dependencies -p:EnableSourceControlManagerQueries=false
cp "$target/bin/Release/net10.0/$lib" obj/compare/after/
if cmp -s "obj/compare/before/$lib" "obj/compare/after/$lib"; then
  echo "Expected different Validation assemblies" >&2
  exit 1
fi
export DOTNET_TieredCompilation=0
i=0
for version in before after after before; do
  dotnet obj/compare/"$version"/Paste.dll --product | tee "obj/compare/$i.log"
  i=$((i+1))
done
python3 compare.py obj/compare
