"""Check the complete experiment grid, then summarize each setup over four processes."""
import csv
from itertools import product
from statistics import median
import sys

names = ("copy", "standard", "value", "standard-builder", "value-builder")
setups = list(product((16, 512, 4096), (1, 64), names))
samples = {}
with open(sys.argv[1] if len(sys.argv) > 1 else "history.csv", newline="") as stream:
    for row in csv.DictReader(stream):
        width, stride, n, count, run = (int(row[k]) for k in
            ("width", "stride", "updates", "snapshots", "pass"))
        key = (width, stride, row["name"], run)
        if key in samples or n != 8192 or count != n // stride:
            raise ValueError(key)
        samples[key] = (float(row["ns_per_update"]), int(row["allocated_bytes"]) / n,
                        int(row["live_delta_bytes"]))
if samples.keys() != {(*setup, run) for setup in setups for run in range(4)}:
    raise ValueError("Missing or unexpected condition")

print("width,stride,name,ns_median,ns_min,ns_max,allocated_B_per_update_median,retained_B_median")
for setup in setups:
    times, allocations, live = zip(*(samples[(*setup, run)] for run in range(4)))
    print(*setup, f"{median(times):.2f}", min(times), max(times),
          f"{median(allocations):.4f}", median(live), sep=",")
