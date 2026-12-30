#!/usr/bin/env bash
# Run in a scratch copy. Compare only trusted local packages. The report scripts write alongside themselves.
set -euo pipefail
if [ "$#" -ne 5 ]; then
  echo "bash reproduce.sh <rc.3 repo> <rc.2 repo> <rc.2 package> <rc.3 package> <empty output>" >&2
  exit 2
fi
X=$(cd "$(dirname "$0")" && pwd)
P=$(realpath "$1/products/Purity")
F=$(realpath "$2/products/Purity")
BASE=$(realpath "$3")
PKG=$(realpath "$4")
OUT=$(realpath -m "$5")
mkdir -p "$OUT"
cd "$P"
python3 -B -m unittest discover -s tests/Field
(cd "$X/oracle" && python3 -B -m unittest && python3 -B run.py "$BASE" "$PKG" --out "$OUT/oracle.json" --require-pass)
dotnet build tests/Field -c Release --disable-build-servers -o "$OUT/field"
for item in late isolate extra repeat; do
    python3 -B "$X/late/prepare.py" "$P" "$OUT/field" "$OUT/$item"
    case "$item" in
        isolate) python3 -B "$X/late/isolate.py" "$OUT/$item" ;;
        extra) python3 -B "$X/extra/prepare.py" "$OUT/$item" "$P" ;;
        repeat) python3 -B "$X/repeat/prepare.py" "$OUT/$item" ;;
    esac
    dotnet build "$OUT/$item" -c Release --disable-build-servers
done
for name in old final; do
    package="$BASE"
    if [ "$name" = final ];then package="$PKG";fi
    cd "$F"
    dotnet "$OUT/field/Field.dll" --prevention "$OUT/$name-cases.json" --census "$OUT/$name-clean.json" --package "$package"
    dotnet "$OUT/late/bin/Release/net11.0/Field.dll" --prevention "$OUT/late-$name.json" --package "$package"
    cd "$P"
    dotnet "$OUT/extra/bin/Release/net11.0/Field.dll" --prevention "$OUT/extra-$name-cases.json" --census "$OUT/extra-$name-clean.json" --package "$package"
done
cd "$F"
PROBES="$OUT/late-final.json" dotnet "$OUT/isolate/bin/Release/net11.0/Field.dll" --prevention "$OUT/isolated.json" --package "$PKG"
PREVIOUS="$BASE" dotnet "$OUT/repeat/bin/Release/net11.0/Field.dll" --package "$PKG" | tee "$OUT/repeat.log"
cd "$P"
for prefix in "" extra-; do
    python3 -B eng/prevention.py "$OUT/$prefix"old-clean.json "$OUT/$prefix"final-clean.json \
        "$OUT/$prefix"old-cases.json "$OUT/$prefix"final-cases.json > "$OUT/$prefix"injections.json
done
python3 -B "$X/late/compare.py" "$OUT"
python3 -B "$X/late/single.py" "$OUT"
python3 -B "$X/review.py" "$OUT" "$F/../.."
python3 -B "$X/repeat/report.py" "$OUT/repeat.log"
