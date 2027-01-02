"""Check the one-MethodSpec cohort independently against both fixed reports."""
from collections import Counter, defaultdict
import csv
import sys


def read(path):
    with open(path, encoding="utf-8", newline="") as rows:
        yield from csv.DictReader(rows, delimiter="\t")


def key(row):
    return row["image"], row["root"]


positions = defaultdict(list)
for row in read(sys.argv[1]):
    positions[key(row)].append(row)

single = {k: row for k, sites in positions.items() if len(sites) == 1 for row in sites
          if row["family"] == "L" and row["form"] == "MethodSpec.MethodDef"}
fixed = {(r["image"], r["token"]): r for r in read(sys.argv[2]) if r["limit"] == "2000"}
results = list(read(sys.argv[3]))
assert len(results) == len(single) == 374 and single.keys() == {key(r) for r in results}
assert len({(r["image"], r["caller"], r["offset"]) for r in results}) == 355
assert len({(r["image"], r["operand"]) for r in results}) == 274
assert sum(r["caller"] != r["root"] for r in results) == 19
columns = ["covered", "gap", "candidate", "target-budget", "join-budget", "unsupported"]
reason = dict(covered="absent", gap="gap", candidate="site")
for row in results:
    source = single[key(row)]
    base = fixed[key(row)]
    assert all(source[k] == row[k] for k in ("caller", "offset", "operand", "opcode"))
    assert base["flat-write-reason"] == "gap" and base["flat-write"] == "Unknown"
    assert base["flat-work"] == row["entry-work"] and int(row["arity"]) > 0
    total = sum(int(row[k]) for k in ("entry-work", "target-work", "join-work"))
    status = row["status"]
    assert status in columns
    assert (total > 2000) == status.endswith("-budget")
    if status in columns[:3]:
        assert int(row["join-work"]) >= 5 + int(row["open"])
        assert status == "candidate" or (status == "covered") == (int(row["open"]) == 0)
    # Every target in this fixed cohort is also an entry in #692. None
    # revisits the substituted site, so the closure must match it directly.
    target = fixed[row["image"], row["target"]]
    if status in reason:
        assert row["target-work"] == target["flat-work"]
        assert int(row["join-work"]) == 5 + int(row["open"])
        assert (target["flat-write"] == "Proved") == (status == "covered")
        assert target["flat-write-reason"] == reason[status]
    else:
        assert status == "target-budget" and target["flat-write-reason"] == "Work limit"

print("image", "n", "definitions", *columns, "candidate-with-gaps", "targets-in-baseline")
for name in sorted({k[0] for k in single} | {"*"}):
    rows = [r for r in results if name in ("*", r["image"])]
    totals = Counter(r["status"] for r in rows)
    print(name, len(rows), len({(r["image"], r["target"]) for r in rows}), *(totals[x] for x in columns),
          sum(r["status"] == "candidate" and int(r["open"]) > 0 for r in rows),
          sum((r["image"], r["target"]) in fixed for r in rows))
