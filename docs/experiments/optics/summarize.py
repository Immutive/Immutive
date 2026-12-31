"""Check the complete paired grid and summarize medians by phase. Python 3.10+."""
import csv
import itertools
from pathlib import Path
from statistics import median

def lines(file):
    return [s.strip() for s in Path(file).read_text().splitlines()
            if s.strip() not in {"", "{", "}"} and
            not s.strip().startswith(("//", "using ", "namespace "))]

shared = lines("Direct.cs")
start = next(i for i, s in enumerate(shared) if "internal static Focus<Folder" in s)
for path in ["Direct.cs", "Fields.cs", "Composed.cs", "Focus.cs",
             "../../../products/StructuralView/examples/ReflectionEditing/OrderEditor.cs"]:
    print(path, len(lines(path)))
print("Direct.Orders (also used by Fields)", len(shared[start:]))
focus = lines("Focus.cs")
first = next(i for i, s in enumerate(focus) if "Inside<U>" in s)
last = next(i for i, s in enumerate(focus) if " Under(" in s)
print("Inside + ByKey", last-first)

for version in ["10", "11"]:
    rows = list(csv.DictReader(Path(f"data/time-{version}.csv").open()))
    variants = ["direct", "composed", "fields"]
    phases = ["prepare", "get", "set", "commit", "fresh"]
    cases = list(itertools.product(["record", "external"], ["1", "3", "10"], phases))
    assert len(rows) == len(cases) * 3 * 12
    assert all(r["runtime"].startswith(version + ".") for r in rows)
    print("\n", rows[0]["runtime"], "median ns / B per operation, paired ratios to direct (median [min,max], wins)")
    for model, depth, phase in cases:
        group = [r for r in rows if (r["model"], r["depth"], r["phase"]) == (model, depth, phase)]
        assert all(int(r["count"]) == (128 if depth == "10" else 512) for r in group)
        assert sorted((int(r["round"]), int(r["order"])) for r in group) == list(itertools.product(range(12), range(3)))
        times = {}
        print(f"{model:8} {depth:>2} {phase:8}", end="")
        for method in variants:
            values = sorted([r for r in group if r["method"] == method], key=lambda r: int(r["round"]))
            assert [int(r["round"]) for r in values] == list(range(12))
            assert sorted(int(r["order"]) for r in values) == [0]*4 + [1]*4 + [2]*4
            times[method] = [float(r["nsOp"]) for r in values]
            alloc = median(float(r["bytesOp"]) for r in values)
            print(f" {method} {median(times[method]):9.1f}/{alloc:<6.0f}", end="")
        for method in variants[1:]:
            ratios = [a/b for a,b in zip(times[method], times["direct"])]
            print(f" {method} {median(ratios):.2f}x [{min(ratios):.2f},{max(ratios):.2f}]"
                  f" {sum(r < 1 for r in ratios):2}/12", end="")
        print()
