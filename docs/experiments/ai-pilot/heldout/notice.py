"""Check the comparison-tool follow-up using the disclosed counts and paired measurements."""
import csv
from pathlib import Path
from statistics import quantiles

def load(name):
    with Path(__file__).with_name(name).open() as file:
        return list(csv.DictReader(file))

ids = {r["id"] for r in load("trials.csv") if r["arm"] == "D"}
counts = load("notice.csv")
if {r["id"] for r in counts} != ids or len(counts) != 10:
    raise ValueError("Expected the same ten submissions")
for row in counts:
    for category in ["new_reject", "changed_diag"]:
        if int(row[category + "_note"]) != int(int(row[category + "_pairs"]) > 1):
            raise ValueError("Notice mismatch")
print("samples", sum(int(r["sampled"]) for r in counts))
for suffix in ["_n", "_pairs", "_other", "_note"]:
    print(suffix, sum(int(v) for r in counts for k, v in r.items() if k.endswith(suffix)))

all_rows = load("notice-cost.csv")
for method, number in [("process", 8), ("warm", 12)]:
    group = [r for r in all_rows if r["method"] == method]
    if len(group) != number * len(ids) or {(r["id"], int(r["rep"])) for r in group} != {
            (t, i) for t in ids for i in range(number)}:
        raise ValueError("Unpaired comparison")
    for metric in (["ms", "bytes"] if method == "warm" else ["ms"]):
        pct = [100 * (float(r["after_" + metric]) / float(r["before_" + metric]) - 1) for r in group]
        q1, mid, q3 = quantiles(pct, n=4)
        print(method, metric, len(pct), "lower", sum(p < 0 for p in pct),
              "quartiles (%)", *(round(p, 3) for p in (q1, mid, q3)))
