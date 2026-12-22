"""Validate the benchmark publication, and require fresh evidence for a stable release."""
import argparse
import csv
from decimal import Decimal
import hashlib
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / "docs"
MANIFEST = DOCS / "publication-evidence.json"
# Fixed comparison matrix, including the two explicit output contracts.
FAMILIES = {
    "sequence": (("BclArray", "BCL ImmutableArray"), ("BclList", "BCL ImmutableList"),
                 ("ValueArray", "ValueArray"), ("ValueList", "ValueList"),
                 ("Badeend", "Badeend"), ("Tree", "Trees")),
    "set": (("BclSet", "BCL ImmutableHashSet"), ("Frozen", "BCL FrozenSet"),
            ("ValueSet", "ValueSet"), ("ValueHashSet", "ValueHashSet"),
            ("Badeend", "Badeend"), ("Tree", "Trees")),
    "dictionary": (("BclImmutable", "BCL ImmutableDictionary"), ("BclFrozen", "BCL FrozenDictionary"),
                   ("ValuePersistent", "ValueDictionary"), ("ValueHash", "ValueHashDictionary"),
                   ("Badeend", "Badeend"), ("ImTools", "ImTools"), ("Trees", "Trees")),
}
OPERATIONS = {
    "sequence": ("Batch", "Construct", "Enumerate", "Equality", "Index", "Snapshot"),
    "set": ("Batch", "Construct", "Enumerate", "Equality", "Lookup", "Snapshot"),
    "dictionary": ("Batch", "Construct", "Enumerate", "MixedLookup", "Snapshot", "Equals"),
}
EXTRA = {
    "set": ("ValueFrozenNativeEquality", "ValueFrozenSharedEquality"),
    "dictionary": ("ValueHashMoveBatch", "ValuePersistentMoveBatch", "BadeendBatch",
                   "FrozenViaHashSnapshot", "FrozenDirectSnapshot", "FrozenNativeEquals",
                   "FrozenSharedEquals", "BclGenericEquals", "ValueHashInterfaceEquals"),
}
INPUT_PATHS = ("src", "benchmarks", "global.json", "Directory.Build.props",
               "Directory.Build.targets", "Directory.Packages.props", "NuGet.Config",
               "nuget.config", ".config/dotnet-tools.json")


def matrix(profile, operation):
    result = []
    for prefix, label in FAMILIES[profile]:
        method = prefix + operation
        if profile == "dictionary":
            if operation == "Equals":
                method = prefix + ("ContentEquals" if prefix in ("BclImmutable", "BclFrozen", "ImTools", "Trees") else "NativeEquals")
            if operation == "Batch" and prefix == "Badeend":
                method, label = "BadeendReusableBatch", "Badeend (reusable)"
        result.append((method, label))
    return result


def required_keys():
    return {(p, method) for p, ops in OPERATIONS.items() for op in ops
            for method, _ in matrix(p, op)} | {(p, method) for p, methods in EXTRA.items() for method in methods}


def load_rows(path):
    rows = {}
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream)
        if reader.fieldnames != ["profile", "method", "mean_ns", "error_ns", "allocated_bytes"]:
            raise ValueError("Unexpected competitive CSV schema")
        for row in reader:
            key = row["profile"], row["method"]
            if key in rows:
                raise ValueError(f"Duplicate measurement: {key}")
            mean, error = Decimal(row["mean_ns"]), Decimal(row["error_ns"])
            alloc = int(row["allocated_bytes"])
            if not mean.is_finite() or not error.is_finite() or mean <= 0 or error < 0 or alloc < 0:
                raise ValueError(f"Invalid measurement: {key}")
            rows[key] = mean, error, alloc
    expected = required_keys()
    if rows.keys() != expected:
        raise ValueError(f"Competitive matrix mismatch: missing {expected - rows.keys()}, unexpected {rows.keys() - expected}")
    return rows


def ratio(value, baseline):
    if not baseline:
        return "—"
    result = Decimal(value) / Decimal(baseline)
    return "<0.01" if 0 < result < Decimal("0.005") else f"{result:.2f}"


def table_rows(rows, profile, operation):
    cases = matrix(profile, operation)
    values = [rows[profile, method] for method, _ in cases]
    result = []
    for i, ((_, label), (mean, error, alloc)) in enumerate(zip(cases, values)):
        if i in (2, 3):
            label = f"**{label}**"
        ratios = [f"{ratio(mean, ref[0])} / {ratio(alloc, ref[2])}" for ref in values[2:4]]
        result.append(f"| {label} | {mean:.2f} | {error:.2f} | {alloc} | {' | '.join(ratios)} |")
    return result


def render_competitive(document, rows):
    # Markers delimit only the numerical tables; headings remain localized.
    start, end = "<!-- competitive:start -->", "<!-- competitive:end -->"
    if document.count(start) != 1 or document.count(end) != 1:
        raise ValueError("Missing or duplicate competitive table markers")
    before, rest = document.split(start)
    block, after = rest.split(end)
    tables = list(re.finditer(r"(?m)^\|---[^\n]*\n(?:\|[^\n]*\n)+", block))
    operations = [(p, op) for p, ops in OPERATIONS.items() for op in ops]
    if len(tables) != len(operations):
        raise ValueError("Missing or extra comparison tables")
    for match, (p, op) in reversed(list(zip(tables, operations))):
        divider = match.group().splitlines()[0]
        replacement = divider + "\n" + "\n".join(table_rows(rows, p, op)) + "\n"
        block = block[:match.start()] + replacement + block[match.end():]
    return before + start + block + end + after


def git(root, *args):
    return subprocess.check_output(["git", "-C", str(root), *args])


def normalize_props(data):
    return re.sub(rb"<Version>[^<]+</Version>", b"<Version>VERSION</Version>", data)


def check_freshness(root, reference, head="HEAD"):
    # Compare committed inputs, not generated/untracked build outputs. A stable
    # version bump alone does not change benchmark behavior.
    paths = git(root, "diff", "--name-only", "-z", reference, head, "--", *INPUT_PATHS).decode().split("\0")
    changed = [p for p in paths if p]
    if "Directory.Build.props" in changed:
        a = git(root, "show", f"{reference}:Directory.Build.props")
        b = git(root, "show", f"{head}:Directory.Build.props")
        if normalize_props(a) == normalize_props(b):
            changed.remove("Directory.Build.props")
    if changed:
        raise ValueError("Publication evidence is stale: " + ", ".join(changed))


def fingerprint(path):
    return hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest()


def check(write=False, release=False):
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    rows = load_rows(DOCS / manifest["competitive_csv"])
    for language in ("en", "ja"):
        path = DOCS / language / "benchmarks.md"
        original = path.read_text(encoding="utf-8")
        generated = render_competitive(original, rows)
        if write:
            path.write_text(generated, encoding="utf-8")
        elif original != generated:
            raise ValueError(f"Benchmark tables differ from CSV: {path}")
    if write:
        return
    required = {manifest["competitive_csv"], manifest["retained_json"], "en/benchmarks.md", "ja/benchmarks.md"}
    if set(manifest["files"]) != required:
        raise ValueError("Incomplete publication evidence fingerprints")
    for name, expected in manifest["files"].items():
        if fingerprint(DOCS / name) != expected:
            raise ValueError(f"Publication evidence changed without review: {name}")
    if release:
        check_freshness(ROOT, manifest["input_reference"])
    print(f"Verified {len(rows)} measurements, bilingual tables and publication fingerprints.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true", help="Regenerate competitive tables only; review all other evidence separately")
    parser.add_argument("--release", action="store_true", help="Also require unchanged measured performance inputs")
    args = parser.parse_args()
    if args.write and args.release:
        parser.error("--write and --release cannot be combined")
    check(args.write, args.release)
