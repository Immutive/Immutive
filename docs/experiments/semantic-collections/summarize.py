"""Combine repeated Semantic.dll runs, retaining each sample in run and round order."""
import csv
from collections import defaultdict
from statistics import median, quantiles
import sys

if len(sys.argv) < 2:
    raise SystemExit("Usage: python3 summarize.py run1.csv [run2.csv ...] > results.csv")

groups = defaultdict(list)
expected = None
for path in sys.argv[1:]:
    seen = set()
    with open(path, newline="") as stream:
        for row in csv.DictReader(stream):
            n, source, op, name, r, count, ns, alloc, live = row.values()
            key = int(n), source, op, name
            if (*key, r) in seen:
                raise SystemExit(f"Duplicate in {path}: {key}, round {r}")
            seen.add((*key, r))
            groups[key].append((count, ns, alloc, live))
    if expected is not None and seen != expected:
        raise SystemExit(f"Runs cover different workloads: {path}")
    expected = seen

out = csv.writer(sys.stdout, lineterminator="\n")
out.writerow("n source operation implementation samples median_ns q1_ns q3_ns median_allocated_B median_live_B iterations ns allocated_B live_B".split())
for key, rows in sorted(groups.items()):
    count, ns, alloc, live = zip(*rows)
    times = [float(t) for t in ns if t]
    if times:
        q1, _, q3 = quantiles(times, method="inclusive")
        stats = [round(v, 3) for v in [median(times), q1, q3, median(map(float, alloc))]] + [""]
    else:
        stats = [""] * 4 + [round(median(map(float, live)), 2)]
    # A single value means that every sample was identical.
    samples = [v[0] if len(set(v)) == 1 else "|".join(v) for v in (count, ns, alloc, live)]
    out.writerow([*key, len(rows), *stats, *samples])
