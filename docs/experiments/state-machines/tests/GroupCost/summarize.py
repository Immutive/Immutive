"""Check every ready burst and summarize paired serial and grouped execution."""
import csv
import math
from pathlib import Path
from statistics import median
import sys


def summarize(path):
    data = {}
    with path.open(encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream):
            key = (int(row["jobs"]), int(row["slow_last_ms"]), int(row["trial"]),
                   int(row["width"]), int(row["job"]))
            if key in data:
                raise ValueError(f"Duplicate row {key}")
            data[key] = row

    totals = []
    for jobs, delay, widths in [(1, 0, [0, 1]), (2, 0, [0, 2]), (8, 0, [0, 8]),
                                (32, 0, [0, 8, 32]), (8, 50, [0, 4, 8])]:
        serial = []
        for width in widths:
            mode = "serial" if width == 0 else "all" if width == jobs else "split"
            stride = width or 1
            commits = 2 * (jobs // stride)
            bursts, first, waits, allocations = [], [], [], []
            for trial in range(1, 9):
                pos = (widths if trial % 2 else widths[::-1]).index(width) + 1
                trial_waits = []
                for job in range(1, jobs + 1):
                    key = (jobs, delay, trial, width, job)
                    row = data.pop(key, None)
                    if not row:
                        raise ValueError(f"Missing row {key}")
                    if row["mode"] != mode or int(row["position"]) != pos or int(row["calls"]) != jobs or \
                            int(row["commits"]) != commits or int(row["commits_at_return"]) != 2 * math.ceil(job / stride):
                        raise ValueError(f"Wrong order, calls or commit count at {key}")
                    elapsed = float(row["burst_us"])
                    allocated = int(row["burst_B"])
                    wait = float(row["wait_us"])
                    if not 0 < wait <= elapsed or not math.isfinite(elapsed) or allocated < 0:
                        raise ValueError(f"Invalid timing or allocation at {key}")
                    if job == 1:
                        bursts.append(elapsed)
                        allocations.append(allocated / jobs)
                        first.append(wait)
                    if elapsed != bursts[-1] or allocated / jobs != allocations[-1]:
                        raise ValueError(f"Inconsistent burst at {key}")
                    if job > 1 and (wait < trial_waits[-1] or (job - 1) % stride and wait != trial_waits[-1]):
                        raise ValueError(f"Impossible order of returned results at {key}")
                    trial_waits.append(wait)
                if bursts[-1] != trial_waits[-1]:
                    raise ValueError("Last result must correspond to burst end")
                waits.extend(trial_waits)

            if width == 0:
                serial = bursts
            # The pooled p95 uses nearest rank. Within a chunk, all callers waited equally long.
            p95 = sorted(waits)[math.ceil(0.95 * len(waits)) - 1]
            ratios = [s / g for s, g in zip(serial, bursts)]
            totals.append([jobs, delay, mode, width, len(bursts), commits,
                           round(median(bursts) / 1000, 3), round(median(first) / 1000, 3),
                           round(median(waits) / 1000, 3), round(p95 / 1000, 3),
                           round(median(jobs * 1e6 / t for t in bursts), 2),
                           round(median(ratios), 3), round(median(allocations), 1)])
    if data:
        raise ValueError(f"Unexpected row {next(iter(data))}")
    out = csv.writer(sys.stdout, lineterminator="\n")
    out.writerow(["jobs", "slow_last_ms", "mode", "width", "trials", "commits", "burst_ms", "first_ms",
                  "job_p50_ms", "job_p95_ms", "jobs_per_s", "paired_speedup", "managed_B_per_job"])
    out.writerows(totals)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: python3 -B summarize.py <group-cost.csv>")
    summarize(Path(sys.argv[1]))
