"""Recompute medians and source sizes from this directory."""
import csv
import math
from pathlib import Path
import statistics
import sys

methods = dict(hand=128, enumerate=1, record=3, minimize=8, queryRaw=64,
               querySmall=64, buildRaw=3, buildSmall=3)
groups = {(lane, method): [] for lane in ["Delayed", "ForgetTicket"] for method in methods}

for name in sys.argv[1:] or ["evidence/a.csv", "evidence/b.csv"]:
    seen = set()
    with open(name, newline="", encoding="utf-8") as f:
        for row in csv.DictReader(f):
            key = row["lane"], row["method"]
            index = key, int(row["round"])
            ns, size = float(row["ns"]), float(row["bytes"])
            if (index in seen or index[1] not in range(8) or int(row["count"]) != methods[key[1]]
                    or not (0 < ns < math.inf and 0 <= size < math.inf)):
                raise ValueError(row)
            seen.add(index)
            groups[key].append((ns, size))
    if len(seen) != len(groups) * 8:
        raise ValueError(f"Missing rows in {name}")

print("lane method samples median_us median_bytes")
for (lane, method), samples in groups.items():
    times, sizes = zip(*samples)
    print(lane, method, len(samples), f"{statistics.median(times)/1000:.3f}", round(statistics.median(sizes)))

print("file nonblank_lines characters_excluding_newlines")
for path in sorted([*Path("Demo").glob("*.cs"), *Path("Generator").glob("*.cs")]):
    lines = [line for line in path.read_text().splitlines() if line.strip()]
    print(path.stem, len(lines), sum(map(len, lines)))
