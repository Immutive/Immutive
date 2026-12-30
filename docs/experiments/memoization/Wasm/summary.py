"""The text capture interleaves Chromium's version, checks and replay rows."""
import csv
import statistics
import sys
from collections import defaultdict

samples = defaultdict(dict)
with open(sys.argv[1]) as f:
    for r in csv.reader(f):
        if len(r) == 10:
            scenario, method, trial, n, ns, allocated, g0, g1, g2, checksum = r
            samples[scenario,method][int(trial)] = float(ns), float(allocated), checksum
assert len(samples) == 20
baseline = {}
for (scenario, method), group in samples.items():
    base = baseline.setdefault(scenario, group)
    assert sorted(group) == list(range(20))
    assert all(group[i][2] == base[i][2] for i in group)
    times, memory, _ = zip(*group.values())
    print(scenario, method, round(statistics.median(times), 2), sorted(times)[18],
          round(statistics.median(memory), 2), sum(group[i][0] < base[i][0] for i in group))
