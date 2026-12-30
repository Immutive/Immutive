"""Count five source variants in isolation using the same two 128-caller hosts."""
import argparse
import csv
import hashlib
import json
import os
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

import profile as probe

HERE = Path(__file__).resolve().parent
SCOPES = {
    "HasInitializers": "INITIALIZERS",
    "Has": "HAS",
    "ParameterValue": "PARAM_VALUE",
    "BoundArgument": "BOUND_ARGUMENT",
    "BoundParameter": "BOUND_PARAMETER",
    "BindTarget": "BIND_TARGET",
    "GenericStorage": "GENERIC_STORAGE",
    "ParameterFlow": "PARAM_FLOW",
}
EXTRA = [*SCOPES.values(), "CONSTRUCT", "BOUND_BODY", "OP_TOTAL", "OP_MAX",
         "INPUT_TOTAL", "INPUT_MAX", "USES_TOTAL", "USES_MAX", "LEVEL", "PROJECT_DEPTH"]
COUNTER = (HERE / "Count.cs").read_text()
NAMES = COUNTER.split('names = "')[1].split('"')[0].split(";") + EXTRA
BYTES = ["CALLBACK", "CHECK", "BODY", "INITIALIZERS", "HAS", "STORED", "REFERENCE"]
ARMS = ["beta5", "selection", "generic", "beta6", "candidate"]


def make_counter():
    # Keep peak counters separate from scoped visits, but reset all at the same boundary.
    source = COUNTER.replace('LOOKUP".Split', 'LOOKUP;' + ';'.join(EXTRA) + '".Split')
    return source.replace("    public static string Read()", """    public static void Peak(int index, long value)
    {
        ref var peak = ref visits[index];
        long current;
        while ((current = Volatile.Read(ref peak)) < value)
            if (Interlocked.CompareExchange(ref peak, value, current) == current) break;
    }

    public static void Charge(int index, int value)
    {
        Interlocked.Add(ref visits[index], value);
        Peak(index + 1, value);
    }

    public static T Bound<T>(int index, T value)
    {
        if (value != null) Hit(index);
        return value;
    }

    public static string Read()""")


def instrument(src, name):
    slots = {method: NAMES.index(tag) for method, tag in SCOPES.items()}
    src = probe.scoped(src, name, slots)
    if name == "PurityAnalyzer.cs":
        # beta.5 and generic construct the root directly, without StartInspection.
        src = src.replace("var check = new Inspection(", "Count.Hit(16); var check = new Inspection(")
    if name == "GenericValues.cs":
        src = src.replace("var bound = receiver.OriginalDefinition.Construct(arguments);",
            f"Count.Hit({NAMES.index('CONSTRUCT')}); var bound = receiver.OriginalDefinition.Construct(arguments);")
    if name == "Inspection.cs":
        lookup = "Model(sources[0].SyntaxTree).GetOperation(sources[0].GetSyntax(token), token)"
        if src.count(lookup) != 1:
            raise ValueError("SourceBody shape changed")
        src = src.replace(lookup, f"Count.Bound({NAMES.index('BOUND_BODY')}, {lookup})")
        # Nested project checks borrow (and return) their caller's budget. Count it once.
        src = src.replace("Inspect(method, entry, 0);", f"""Inspect(method, entry, 0);
        Count.Peak({NAMES.index('PROJECT_DEPTH')}, referenceDepth);
        if (consumer == null)
        {{
            Count.Charge({NAMES.index('OP_TOTAL')}, 4096 - remaining);
            Count.Charge({NAMES.index('INPUT_TOTAL')}, 256 - inputBudget);
            Count.Charge({NAMES.index('USES_TOTAL')}, 4096 - useBudget);
        }}""")
        src = src.replace("int level = depth + children.Count - start;",
            f"int level = depth + children.Count - start; Count.Peak({NAMES.index('LEVEL')}, level);")
    return src


def digest(files):
    return hashlib.sha256(b"".join(f.name.encode() + b"\0" + f.read_bytes() + b"\0"
                                  for f in sorted(files))).hexdigest()


def run(arm, product, perf, expected, rows):
    with TemporaryDirectory() as d:
        tmp = Path(d)
        root = tmp / "run"
        root.mkdir()
        counter = tmp / "MatrixCounts.cs"
        counter.write_text(make_counter())
        cmd, dll = probe.build(root, product, "10.0.405", instrument, counter)
        probe.inputs(root, perf)
        meta = {"source": digest((product / "src/Immutive.Purity").glob("*.cs")),
                "inputs": digest((root / "inputs").glob("*.cs"))}
        for suite in ("single", "projects"):
            trial = probe.edit(root, suite, cmd, dll)
            for field in ("roslyn", "runtime", "processors"):
                if trial[field] != expected[field]:
                    raise ValueError(f"{field} differs from paired profile")
            if suite == "single" and not trial["precancelled"] or suite == "projects" and trial["concurrent_snapshots"] != 4:
                raise ValueError("Missing cancellation or overlapping snapshots")
            if [s["clock"] for s in trial["edits"]] != [True, False] or trial["initial"]["diagnostics"]:
                raise ValueError("Invalid warmup or edits")
            for sample in trial["edits"]:
                mode = "clock" if sample["clock"] else "restore"
                if sample["proof"] != expected["proof"][f"{suite}/{mode}"]:
                    raise ValueError(f"{arm} {suite} {mode} changed diagnostics")
                for stage in ("selection", "complete"):
                    data = sample[stage]
                    row = {key: data[key][0] for key in NAMES}
                    row.update({key + "_B": data[key][1] for key in BYTES})
                    if not row["ROOT"] or row["BOUND_BODY"] != row["BODY"] or not row["OP_MAX"]:
                        raise ValueError("Missing root, body or budget probe")
                    if row["OP_MAX"] > 4096 or row["INPUT_MAX"] > 256 or row["USES_MAX"] > 4096:
                        raise ValueError("A root exceeded its budget")
                    rows.append(dict(arm=arm, suite=suite, edit=mode, phase=stage, **row))
            print(arm, suite, len(rows), flush=True)
        return meta


def verify(rows, manifests, expected):
    if len(rows) != 40 or len({info["inputs"] for info in manifests.values()}) != 1:
        raise ValueError("Missing or inconsistent inputs")
    # Different root selection work may lead to the same set of obligations.
    stable = ("CALLBACK", "ROOT", "CHECK", "SYMBOL", "BODY", "GET_MODEL", "LOOKUP",
              "BOUND_BODY", "HELPER", "VISITED", "QUERY", "ROW", "FIELDS", "STORED",
              "OP_TOTAL", "OP_MAX", "INPUT_TOTAL", "INPUT_MAX", "USES_TOTAL", "USES_MAX",
              "LEVEL", "PROJECT_DEPTH")
    grouped = {}
    for row in rows:
        key = row["suite"], row["edit"], row["phase"]
        values = tuple(row[metric] for metric in stable)
        if values != grouped.setdefault(key, values):
            raise ValueError(f"Check counts differ at {key} in {row['arm']}")
    if len(grouped) != 8:
        raise ValueError("Incomplete edit matrix")
    timing = HERE.parent / "isolation.json"
    if timing.exists():
        runs = json.loads(timing.read_text())
        for suite in ("single", "projects"):
            for group in runs[suite]["groups"]:
                for arm in ARMS[:4]:
                    for edit in group[arm]["edits"]:
                        mode = "clock" if edit["clock"] else "restore"
                        if edit["proof"] != expected["proof"][f"{suite}/{mode}"]:
                            raise ValueError(f"Different package diagnostics for {arm} {suite}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("products", nargs=5, type=Path, help=", ".join(ARMS))
    args = parser.parse_args()
    sys.path.insert(0, str(args.products[-1].resolve()))
    from eng import performance as perf
    os.environ["DOTNET_PROCESSOR_COUNT"] = "2"
    expected = json.loads((HERE / "proof.json").read_text())
    args.output.mkdir(exist_ok=True)
    rows, manifests = [], {}
    for arm, path in zip(ARMS, args.products):
        manifests[arm] = run(arm, path.resolve(), perf, expected, rows)
        with (args.output / "matrix.tsv").open("w", newline="") as out:
            writer = csv.DictWriter(out, fieldnames=rows[0], delimiter="\t", lineterminator="\n")
            writer.writeheader()
            writer.writerows(rows)
        (args.output / "matrix.json").write_text(json.dumps(manifests, indent=2) + "\n")
    verify(rows, manifests, expected)


if __name__ == "__main__":
    main()
