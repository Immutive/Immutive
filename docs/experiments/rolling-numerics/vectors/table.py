"""Reproduce the compact accuracy and timing table from recorded rows."""
import csv
from statistics import median

with open("accuracy.csv") as f:
    results = list(csv.DictReader(f))
with open("timing.csv") as f:
    timing = list(csv.DictReader(f))
for arm in dict.fromkeys(r["arm"] for r in results):
    print(arm)
    for op in ("sum", "dot", "norm"):
        rows = [r for r in results if (r["arm"], r["op"]) == (arm, op)]
        assert len(rows) in (19, 20)
        bad = [r["case"] for r in rows if r["status"] == "fail"]
        measurements = [r for r in timing if (r["arm"], r["op"]) == (arm, op)]
        assert len(measurements) == 12
        ns = [median(float(r['ns_per_call']) for r in measurements if int(r['length']) == n)
              for n in (16, 512, 4096)]
        print(op, f"{len(rows)-len(bad)}/{len(rows)}", [round(t) for t in ns],
              max(float(r['bytes_per_call']) for r in measurements), bad)
