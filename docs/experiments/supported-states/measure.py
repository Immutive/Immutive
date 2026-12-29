"""Three paths, matched effects and journal boundaries, rotating sample order."""

import csv
from io import StringIO
import os
from pathlib import Path
from statistics import median
import subprocess
import sys

HERE = Path(__file__).resolve().parent
DLL = HERE / "bin/Release/net10.0/Supported.dll"
METHODS = ("hand", "shared", "steps")


def run(folder):
    env = dict(os.environ, DOTNET_TieredCompilation="0", DOTNET_NOLOGO="1")
    if hasattr(os, "sched_getaffinity"):
        cpu = min(os.sched_getaffinity(0))
        os.sched_setaffinity(0, {cpu})
        print(f"CPU {cpu}")
    groups = {}
    for process in range(5):
        raw = subprocess.check_output(["dotnet", DLL, "measure"], env=env, text=True)
        for row in csv.DictReader(StringIO(raw)):
            if int(row["checksum"]) != 1250225000:
                raise ValueError("Incorrect result")
            key = row["case"], row["path"]
            groups.setdefault(key, {}).setdefault(process, []).append(row)
    if len(groups) != 8:
        raise ValueError("Incomplete workload")
    folder.mkdir(exist_ok=True, parents=True)
    with (folder / "samples.csv").open("w", newline="") as data, (folder / "costs.csv").open("w", newline="") as costs:
        samples = csv.writer(data, lineterminator="\n")
        summary = csv.writer(costs, lineterminator="\n")
        samples.writerow(["case", "path", "process", "sample", "hand_ns", "shared_ns", "steps_ns",
                          "hand_bytes", "shared_bytes", "steps_bytes", "checksum"])
        summary.writerow(["case", "path", "hand_ns", "shared_ns", "steps_ns", "median_ratio",
                          "min_ratio", "max_ratio", "steps_ratio", "max_bytes_per_batch"])
        for key, batches in groups.items():
            times, ratios, step_ratios, allocations = [], [], [], []
            if len(batches) != 5:
                raise ValueError("Missing process")
            for process, rows in batches.items():
                if [int(row["sample"]) for row in rows] != list(range(15)):
                    raise ValueError("Missing samples")
                for row in rows:
                    samples.writerow([*key, process, *list(row.values())[2:]])
                    allocations.extend(int(row[m + "_bytes"]) for m in METHODS)
                times.append([median(float(row[m + "_ns"]) for row in rows) for m in METHODS])
                ratios.append(median(float(r["shared_ns"]) / float(r["hand_ns"]) for r in rows))
                step_ratios.append(median(float(r["steps_ns"]) / float(r["hand_ns"]) for r in rows))
            values = [*map(median, zip(*times)), median(ratios), min(ratios), max(ratios), median(step_ratios)]
            summary.writerow([*key, *(f"{x:.3f}" for x in values), max(allocations)])
    print((folder / "costs.csv").read_text(), end="")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 -B measure.py <output-directory> (after dotnet build -c Release)")
    run(Path(sys.argv[1]))
