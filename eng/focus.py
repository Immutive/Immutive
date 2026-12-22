"""Select a conservative product-level test scope for this trial only."""
import os
from pathlib import Path
import subprocess
import sys
from time import monotonic

ROOT = Path(__file__).resolve().parents[1]
PRODUCTS = ("Immutability", "StructuralView", "ValueCollections")


def select(paths):
    selected = set()
    for path in paths:
        parts = path.split("/", 2)
        if len(parts) != 3 or parts[0] not in ("products", "checks") or parts[1] not in PRODUCTS:
            return set(PRODUCTS)
        selected.add(parts[1])
    return selected or set(PRODUCTS)


def changes():
    base = os.environ.get("BEFORE", "")
    if not base or not base.strip("0"):
        return []
    result = subprocess.run(["git", "diff", "--no-renames", "--name-only", "-z", base, "HEAD"],
                            cwd=ROOT, stdout=subprocess.PIPE)
    if result.returncode:
        return []
    return [os.fsdecode(item) for item in result.stdout.split(b"\0") if item]


def run(product, *args):
    subprocess.run(args, cwd=ROOT / "products" / product, check=True)


def verify(product):
    if product == "Immutability":
        for fw in ("net10.0", "net11.0"):
            run(product, "dotnet", "run", "--project", "eng/poc-imm", "-c", "Release", "-f", fw)
    else:
        run(product, sys.executable, "-m", "unittest", "discover", "-s", "eng/quality")
        if product == "StructuralView":
            for name in ("InvariantsContracts", "InvariantsEditingContracts"):
                run(product, "dotnet", "run", "--project", "tests/" + name, "-c", "Release", "-f", "net10.0")
        else:
            run(product, "dotnet", "test", "tests/Immutive.ValueCollections.Tests", "-c", "Release")
    for check in sorted((ROOT / "checks" / product).glob("*.py")):
        run(product, sys.executable, str(check))


def self_test():
    all_products = set(PRODUCTS)
    for product in PRODUCTS:
        assert select([f"products/{product}/src/file.cs"]) == {product}
        assert select([f"checks/{product}/probe.py"]) == {product}
    assert select(["products/Immutability/x", "products/StructuralView/y"]) == set(PRODUCTS[:2])
    for changeset in ([], ["eng/new.py"], ["products/Future/x"], ["products/StructuralView/y", "global.json"]):
        assert select(changeset) == all_products
    print("PASS 11 scope cases", flush=True)


if __name__ == "__main__":
    self_test()
    if sys.argv[1:] != ["--self-test"]:
        paths = changes()
        scope = sorted(select(paths))
        print("SCOPE", len(paths), scope, flush=True)
        for name in scope:
            start = monotonic()
            verify(name)
            print("VERIFIED", name, round(monotonic() - start, 2), flush=True)
