"""Audit the same contract lookup used by the analyzer against both .NET targeting packs."""
import argparse
from collections import Counter, defaultdict
import csv
import hashlib
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
TOOL = ROOT / "tools/FrameworkInventory"
# Fingerprint the ordered API identities and decisions, not just the totals.
PACKS = {
    "10.0.16": "5626862fea70891aebf40cde1c34387c57a1f9ee70eb09831a1c54d905a972c3",
    "11.0.1": "2c9a76a95b968122f03a2073867197ac5b1c035f39d2a09fab4267f83de83062",
}
CATEGORIES = ("Pure", "Impure", "Conditional", "Unknown")


def verify_examples(rows):
    # Check meaning as well as the complete table fingerprint. The signature of
    # TryParse permits a write, but the reference declaration proves no effect.
    examples = {
        "F:System.Int32.MaxValue": dict(Basis="Literal", Write="None", Category="Unknown"),
        "F:System.String.Empty": dict(Basis="Storage", Read="StaticField"),
        "P:System.Environment.CurrentDirectory": dict(Scope="Getter", Shape="Getter|Setter", Write="None"),
        "E:System.Console.CancelKeyPress": dict(Basis="Event"),
        "M:System.Action.Invoke": dict(Basis="Delegate"),
        "M:System.Int32.TryParse(System.String,System.Int32@)": dict(Basis="Location", Write="Unknown"),
        "P:System.Type.Namespace": dict(Basis="Dispatch"),
        "M:System.Convert.ToInt32(System.Int64)": dict(Category="Pure", Exception="Possible"),
        "M:System.String.GetHashCode": dict(Category="Impure", Determinism="ProcessDependent", Write="None"),
        "M:System.String.GetHashCode(System.StringComparison)": dict(Write="Conditional"),
        "M:System.String.GetHashCode(System.ReadOnlySpan{System.Char},System.StringComparison)": dict(Write="Conditional"),
        "M:System.String.StartsWith(System.String,System.StringComparison)": dict(Write="Conditional"),
        "M:System.String.Equals(System.String,System.String,System.StringComparison)": dict(Write="Conditional"),
        "M:System.OperatingSystem.IsLinux": dict(Determinism="PlatformDependent"),
        "M:System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(System.Int32)": dict(Category="Pure"),
        "M:System.String.ToUpper": dict(Category="Impure", Read="Culture"),
    }
    for name, expected in examples.items():
        actual = rows[name]
        if not expected.items() <= actual.items():
            raise ValueError(f"{name} expected {expected}, found {actual}")


def next_check(item, status, flags):
    """First review step, not a decision about all executions of a method."""
    if item["Basis"] == "Catalog":
        return "CheckCallSite"
    if item["Kind"] == "Field":
        return "Constant" if item["Basis"] == "Literal" else "CheckStorage"
    if status in ("NoMatch", "Ambiguous"):
        return "ResolveImplementation"
    if item["Basis"] in ("Dispatch", "Delegate") or "Abstract" in status:
        return "ResolveDispatch"
    if "NoIL" in status:
        return "InspectRuntime"
    if status == "IntegerLeafIL":
        return "ReviewIntegerLeaf"
    if flags & {"StaticWrite", "IndirectWrite", "InstanceWrite"}:
        return "TraceWriteTarget"
    if flags & {"Synchronized", "Volatile"}:
        return "InspectSynchronization"
    if "StaticRead" in flags:
        return "TraceStaticInput"
    if item["Basis"] == "Callback":
        return "TraceCallback"
    if flags & {"Call", "IndirectCall"}:
        return "InspectCallees"
    if flags & {"Throw", "Checked", "Division", "Handlers"}:
        return "CheckExceptions"
    if flags & {"IndirectRead", "InstanceRead", "Address"}:
        return "TraceStorage"
    if "Initializer" in flags:
        return "CheckInitializer"
    return "ReviewBody"


def correlate(version, out, declarations):
    # Join by declaration ID only to locate possible evidence. Facades and
    # type forwarding can put the body in an entirely different assembly.
    # Never change a catalog classification on the basis of this report.
    runtime = defaultdict(list)
    with (out / f"{version}-runtime.tsv").open(encoding="utf-8") as source:
        for row in csv.DictReader(source, delimiter="\t"):
            if row["Runtime"] != version:
                raise ValueError("Runtime version mismatch")
            runtime[row["MemberId"]].append(row)
    counts = Counter()
    examples = {
        "M:System.Action.Invoke": "ResolveDispatch",
        "M:System.Collections.Generic.List`1.Add(`0)": "TraceWriteTarget",
        "P:System.String.Length": "TraceStorage",
        "P:System.Globalization.CultureInfo.CurrentCulture": "CheckCallSite",
        "F:System.Int32.MaxValue": "Constant",
        "M:System.OperatingSystem.IsLinux": "CheckCallSite",
    }
    path = out / f"{version}-review.tsv"
    with path.open("w", encoding="utf-8", newline="") as target:
        writer = csv.writer(target, delimiter="\t", lineterminator="\n")
        writer.writerow(("Assembly", "Id", "Basis", "Category", "Scope", "Observation", "Instructions", "NextCheck", "RuntimeTokens"))
        for name, item in declarations.items():
            matches = runtime.get(name, [])
            if item["Scope"] == "Getter":
                matches = [m for m in matches if m["MethodKind"] == "PropertyGet"]
            flags = set()
            tokens = []
            if item["Kind"] == "Field":
                status = "StorageOnly"
            elif not matches:
                status = "NoMatch"
            elif (len({m["Assembly"] for m in matches}) > 1 or
                  len({m["Id"] for m in matches}) < len(matches)):
                status = "Ambiguous"
            else:
                # Accessors outside the catalog are grouped by declaration.
                # Getter contracts have already excluded setters above.
                status = "|".join(sorted({m["Body"] for m in matches}))
                for m in matches:
                    flags.update(m["Instructions"].split("|"))
                    tokens.append(m["Assembly"] + ":" + m["Token"])
            if name == "P:System.Globalization.CultureInfo.CurrentCulture" and (
                    len(tokens) != 1 or "StaticWrite" in flags or "StaticRead" not in flags):
                raise ValueError("CurrentCulture must include only its getter")
            counts[status] += 1
            review = next_check(item, status, flags)
            if name in examples and examples.pop(name) != review:
                raise ValueError(f"Unexpected review step for {name}: {review}")
            writer.writerow((item["Assembly"], name, item["Basis"], item["Category"], item["Scope"], status,
                             "|".join(sorted(flags - {"-"})) or "-", review, "|".join(tokens) or "-"))
    print(version, "observations", dict(sorted(counts.items())))
    if examples or not counts["ObservedIL"] or not counts["IntegerLeafIL"]:
        raise ValueError("Runtime evidence could not be associated with reference declarations")


def audit(out, check, runtime=False):
    out.mkdir(parents=True, exist_ok=False)
    dotnet = Path(shutil.which("dotnet")).resolve()
    packs = dotnet.parent / "packs/Microsoft.NETCore.App.Ref"
    subprocess.run([dotnet, "build", TOOL, "-c", "Release", "-m:1", "-v:q"], cwd=ROOT, check=True)
    runner = TOOL / "bin/Release/net10.0/FrameworkInventory.dll"
    stale, records, changed = [], [], []
    for version, expected in PACKS.items():
        path = out / (version + ".tsv")
        subprocess.run([dotnet, runner, packs / version, path], cwd=ROOT, check=True)
        if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
            changed.append(version)
        stale.append(set(Path(str(path) + ".unmatched").read_text(encoding="utf-8").splitlines()))
        counts = defaultdict(Counter)
        members, declarations = {}, {}
        reasons = Counter()
        with path.open(encoding="utf-8") as source:
            for row in csv.DictReader(source, delimiter="\t"):
                category = row["Category"]
                if category not in CATEGORIES:
                    raise ValueError(row)
                counts[row["Namespace"]][category] += 1
                if row["Id"] in declarations or not all(row.values()):
                    raise ValueError(f"Ambiguous or incomplete declaration: {row}")
                if (category == "Unknown") != (row["Basis"] != "Catalog"):
                    raise ValueError(f"Invalid evidence: {row}")
                declarations[row["Id"]] = row
                reasons[row["Basis"]] += 1
                members[row["Assembly"], row["Id"]] = "|".join(
                    row[k] for k in ("Rule", "Basis", "Read", "Write", "Determinism", "Exception", "Condition", "Shape", "Scope"))
        verify_examples(declarations)
        print(version, "review reasons", dict(sorted(reasons.items())))
        if runtime:
            folder = dotnet.parent / "shared/Microsoft.NETCore.App" / version
            subprocess.run([dotnet, runner, "--runtime", folder, out / f"{version}-runtime.tsv"],
                           cwd=ROOT, check=True)
            correlate(version, out, declarations)
        records.append(members)
        with (out / (version + "-namespaces.tsv")).open("w", encoding="utf-8", newline="") as target:
            writer = csv.writer(target, delimiter="\t", lineterminator="\n")
            writer.writerow(("Namespace", *CATEGORIES))
            for namespace, totals in sorted(counts.items()):
                writer.writerow((namespace, *(totals[k] for k in CATEGORIES)))
    before, after = records
    with (out / "changes.tsv").open("w", encoding="utf-8", newline="") as target:
        writer = csv.writer(target, delimiter="\t", lineterminator="\n")
        writer.writerow(("Assembly", "Id", *PACKS))
        for key in sorted(before.keys() | after.keys()):
            if before.get(key) != after.get(key):
                writer.writerow((*key, before.get(key, "-"), after.get(key, "-")))
    if missing := set.intersection(*stale):
        raise ValueError(f"Rules matching neither targeting pack: {sorted(missing)}")
    if check and changed:
        raise ValueError(f"Review API or contract changes for {changed} before updating PACKS")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="New report directory")
    parser.add_argument("--check", action="store_true", help="Require reviewed inventory fingerprints")
    parser.add_argument("--runtime", action="store_true", help="Scan the corresponding trusted local runtime DLLs")
    args = parser.parse_args()
    audit(args.out.resolve(), args.check, args.runtime)
