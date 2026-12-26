"""Summarize the last line of Editor --measure stdout. Times are milliseconds."""
import json
import math
from statistics import median
import sys

data = json.loads(sys.stdin.read().strip().splitlines()[-1])
rows = data["rows"]
if sys.argv[1:] not in ([], ["--control"], ["--dispatch"]):
    raise ValueError("Use --control or --dispatch only for the corresponding control")
mode = sys.argv[1] if len(sys.argv) == 2 else "--measure"
# Older logs did not label the two original modes. Never infer a probe from zero warnings.
if data.get("mode") != mode and ("mode" in data or mode == "--dispatch"):
    raise ValueError("The requested mode does not match the measurement")
control_only = mode != "--measure"
types = ["double[]", "IReadOnlyList<double>", "ImmutableArray<double>"]
if data["models"] != 1000 or data["parents"] != 50 or len(rows) != 60:
    raise ValueError("Expected 20 rounds on a 1,000-type project")
for i, row in enumerate(rows):
    if (row["round"] != i // 3 or row["type"] != types[i % 3] or row["controlFirst"] != (i // 3 % 2 == 0)
            or row["control"]["Warnings"] != 0 or row["package"]["Warnings"] != (0 if control_only or i % 3 == 2 else 51)):
        raise ValueError(row)


def percentile95(values):
    return sorted(values)[math.ceil(.95 * len(values)) - 1]


def stats(values):
    if not all(math.isfinite(x) for x in values):
        raise ValueError("Invalid value")
    return dict(median=round(median(values), 3), p95=round(percentile95(values), 3))


within = True
for name, scale, budget in [("Milliseconds", 1, 250), ("AllocatedBytes", 1024 ** 2, 32)]:
    control, package = ([row[arm][name] / scale for row in rows] for arm in ("control", "package"))
    if min(control + package) <= 0:
        raise ValueError("Invalid measurement")
    delta = [b - a for a, b in zip(control, package)]
    within &= percentile95(delta) <= budget
    print("ms" if scale == 1 else "MiB", "control", stats(control), "package", stats(package), "paired delta", stats(delta))
if "CpuMilliseconds" in rows[0]["control"]:
    print("process CPU ms (paired delta)", stats([
        row["package"]["CpuMilliseconds"] - row["control"]["CpuMilliseconds"] for row in rows]))
if control_only:
    print(mode, "control only, no immutability verdict")
else:
    print("Within provisional budgets" if within else "Investigate and repeat")
