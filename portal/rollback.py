"""Rehearse isolated product updates and recovery against a complete local preview."""
import argparse
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

from assemble import build, inventory, require
from views import EXAMPLES


def compare(before, after, *products):
    require(before.keys() == after.keys(), "Snapshot paths changed")
    actual = {name for name in before if before[name] != after[name]}
    expected = {f"{product}/{locale}index.html" for product in products for locale in ("", "ja/")}
    if products:
        expected.add("portal.json")
    require(actual == expected, f"Unexpected difference: {sorted(actual ^ expected)}")
    print(f"Changed {sorted(actual)}, unchanged {len(before) - len(actual)} files")


def update(previous, destination, product, line):
    # Inject a visible example in memory. The input site and repository stay unchanged.
    with patch.dict(EXAMPLES, {product: EXAMPLES[product] + "\n" + line}):
        build(destination, previous=previous, product=product)
    for locale in ("", "ja"):
        page = destination / product / locale / "index.html"
        require(line in page.read_text(encoding="utf-8"), f"Missing example in {page}")
    return inventory(destination)


def rehearse(site):
    initial = inventory(site)
    require("StructuralView/versions.json" in initial, "Include the StructuralView archive")
    with TemporaryDirectory() as folder:
        one, both, partial, restored = (Path(folder) / name for name in ("one", "both", "partial", "restored"))
        first = update(site, one, "ValueCollections", "Console.WriteLine(a.Count); // 3")
        compare(initial, first, "ValueCollections")
        second = update(one, both, "Invariants", "// Window.TryCreate(10, 20, out _, out _) → true")
        compare(first, second, "Invariants")
        compare(initial, second, "ValueCollections", "Invariants")
        # Restoring the whole site here would discard a subsequent unrelated change.
        build(partial, previous=both, product="ValueCollections", restore=site)
        recovered = inventory(partial)
        compare(second, recovered, "ValueCollections")
        compare(initial, recovered, "Invariants")
        build(restored, previous=partial, product="Invariants", restore=site)
        compare(initial, inventory(restored))
        require(inventory(site) == initial, "Input snapshot changed")
        print("PASS isolated rollback, later product change preserved, full recovery verified")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("site", type=Path)
    rehearse(parser.parse_args().site)
