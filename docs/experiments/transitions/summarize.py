"""Summarize the recorded trials. Run from docs/experiments/transitions."""
import csv
import sys
from collections import defaultdict
from pathlib import Path
from statistics import median

trials = defaultdict(dict)
with Path(sys.argv[1] if len(sys.argv) > 1 else "data/timing.csv").open(encoding="utf-8") as f:
    for row in csv.DictReader(f):
        key = row["case"], row["engine"]
        index = int(row["trial"])
        assert index not in trials[key]
        trials[key][index] = float(row["ns_per_op"]), float(row["bytes_per_op"])
assert len(trials) == 17
print("case,engine,median_ns,min_ns,max_ns,median_B,paired_median_vs_hand,paired_min,paired_max")
for (case, engine), samples in trials.items():
    assert set(samples) == set(range(12))
    ns, allocated = zip(*samples.values())
    if case != "native_graph":
        baseline = trials[case, "Hand"]
        ratio = [samples[i][0] / baseline[i][0] for i in samples]
        paired = f"{median(ratio):.2f},{min(ratio):.2f},{max(ratio):.2f}"
    else:
        paired = "-,-,-"
    print(f"{case},{engine},{median(ns):.2f},{min(ns):.2f},{max(ns):.2f},{median(allocated):.2f},{paired}")

print()
print("file,nonblank_lines,bytes")
for name in ["Compare/Hand.cs", "Compare/Existing.cs", "Compare/Fluent.cs",
             "Compare/Diagram.cs", "Generate/Stock.plantuml", "Generate/Program.cs",
             "Compare/obj/Stock.cs"]:
    data = Path(name).read_bytes()
    print(f"{name},{sum(bool(s.strip()) for s in data.splitlines())},{len(data)}")
