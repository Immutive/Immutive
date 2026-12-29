"""Summarize all warm batches, without excluding outliers."""
import csv
from pathlib import Path
from statistics import median
import sys

root = Path(sys.argv[1]) if sys.argv[1:] else Path(__file__).parent / "evidence"
plans = ["manual", "known", "access", "edge", "uniform", "local", "all"]
rows = {}
for i in range(1, 4):
    with (root / f"time{i}.csv").open(newline="") as f:
        for r in csv.DictReader(f):
            key = i, r["plan"], int(r["round"])
            if key in rows or float(r["ns"]) <= 0 or int(r["iterations"]) <= 0:
                raise ValueError(r)
            rows[key] = r
if len(rows) != 147:
    raise ValueError("missing batches")
print("plan cases steps median_us min_us max_us median_B")
for plan in plans:
    group = [rows[i, plan, j] for i in range(1, 4) for j in range(7)]
    (count, steps), = {(r["cases"], r["steps"]) for r in group}
    times = [float(r["ns"]) / 1000 for r in group]
    allocated = median(float(r["bytes"]) for r in group)
    print(plan, count, steps, f"{median(times):.3f}", f"{min(times):.3f}", f"{max(times):.3f}", round(allocated))
