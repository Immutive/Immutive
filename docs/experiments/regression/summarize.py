"""Compare generated code with the same handwritten assertions, within each pair."""
import csv
import math
from pathlib import Path
from statistics import median
import sys

root = Path(sys.argv[1]) if sys.argv[1:] else Path(__file__).parent / "evidence"


def read(project, fields):
    result = {}
    for index in range(1, 4):
        with (root / f"{project}{index}.csv").open(newline="") as f:
            for row in csv.DictReader(f):
                key = (index, *(row[name] for name in fields))
                ns, size = float(row["ns"]), float(row["bytes"])
                if key in result or not (0 < ns < math.inf and 0 <= size < math.inf):
                    raise ValueError(row)
                result[key] = (ns, size, int(row["iterations"]), int(row.get("gen0", "0")))
    return result


demo, reverse = [read(p, ["lane", "pair", "method"]) for p in ["Demo", "Reverse"]]
plans = read("Discover", ["phase", "round"])
if len(demo) != 216 or len(reverse) != 216 or len(plans) != 54:
    raise ValueError("incomplete samples")
print("lane hand_ns generated_ns median_ratio min_ratio max_ratio hand_B generated_B median_extra_B max_extra_B")
for lane in ["Sync", "Inline", "Delayed"]:
    pairs = [[table[p, lane, str(i), m] for m in ["hand", "generated"]]
             for table in [demo, reverse] for p in range(1, 4) for i in range(12)]
    if any(row[2] != 4096 for pair in pairs for row in pair):
        raise ValueError("iteration count")
    ratios = [g[0] / h[0] for h, g in pairs]
    extra = [g[1] - h[1] for h, g in pairs]
    data = [median(h[0] for h, g in pairs), median(g[0] for h, g in pairs),
            median(ratios), min(ratios), max(ratios),
            median(h[1] for h, g in pairs), median(g[1] for h, g in pairs), median(extra), max(extra)]
    print(lane, *(f"{x:.3f}" for x in data))
    swapped = sum(h[1] == y[1] and g[1] == x[1] for (h, g), (x, y) in zip(pairs[:36], pairs[36:]))
    print("same allocations by position after swap", swapped, "/ 36")

print("phase median_us median_B")
for phase in ["derive", "select", "emit"]:
    rows = [plans[p, phase, str(i)] for p in range(1, 4) for i in range(6)]
    if any(r[2] != (1 if phase == "derive" else 128) for r in rows):
        raise ValueError("iteration count")
    print(phase, f"{median(r[0] for r in rows)/1000:.3f}", f"{median(r[1] for r in rows):.3f}")
print("file nonblank_lines bytes")
for path in sorted(Path(__file__).parent.glob("*/*.cs")):
    print(f"{path.parent.name}/{path.name}", sum(bool(s.strip()) for s in path.read_text().splitlines()), path.stat().st_size)
