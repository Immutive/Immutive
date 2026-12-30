#!/bin/bash
# Arguments: proposed checkout, trusted Purity nupkg, new result directory.
set -euo pipefail
export DOTNET_PROCESSOR_COUNT=2 UseSharedCompilation=false NuGetAudit=false
checkout=$(realpath "$1")
package=$(realpath "$2")
mkdir "$3"
out=$(realpath "$3")
scripts=$(realpath "$(dirname "$0")")
cd "$scripts"
cp -R controls consumer "$out/"
cd "$out"
base=f0c236e54ffb22092d3932494cc3fc33ea52e18164b2d6021e662954c59a45e3
product=products/StructuralView
rules=$product/src/StructuralView/Definitions.Rules.cs
git -C "$checkout" archive "$base" "$product" | tar -xf -
dotnet --info > dotnet.txt
sha256sum "$package" "$checkout/$rules" > inputs.txt
dotnet build controls -c Release -m:1 -p:Checkout="$checkout"
dotnet controls/bin/Release/net11.0/Controls.dll "$checkout" "$package" | tee controls.txt
build() {
    dotnet build "$product/src/StructuralView" -c Release -m:1
    cp "$product/src/StructuralView/bin/Release/net10.0/Immutive.StructuralView.dll" "$1.dll"
}
build original
python3 - "$rules" "$checkout/$rules" <<'PY'
from pathlib import Path
import sys
original, candidate = map(Path, sys.argv[1:])
def contract(text):
    return text[text.index("        var contract = previous.Contract ?? declared;"):text.index("        fieldRules[RuleKey(path)] = previous with")]
before = original.read_text()
original.write_text(before.replace(contract(before), contract(candidate.read_text())))
PY
build contract
cp "$checkout/$rules" "$rules"
build both
dotnet build consumer -c Release -m:1 -p:Library="$out/$product/src/StructuralView/bin/Release/net10.0/Immutive.StructuralView.dll"
python3 -B "$scripts/measure.py" consumer/bin/Release/net10.0/Consumer.dll samples.csv original.dll contract.dll both.dll | tee medians.txt
if [[ -n "${PAIR_CPU:-}" ]]; then
    taskset -c "$PAIR_CPU" python3 -B "$scripts/measure.py" consumer/bin/Release/net10.0/Consumer.dll paired.csv original.dll both.dll | tee paired.txt
fi
