"""Aggregate unmodified timing rows. Probe trials have one additional real write."""
import csv
from math import ceil
from statistics import median
import sys


def summarize(path):
    with open(path, newline="") as source:
        rows = list(csv.DictReader(source))
    grouped = {}
    for row in rows:
        key = (int(row["jobs"]), row["mode"], int(row["delay_index"]), int(row["probe"]))
        grouped.setdefault(key, {}).setdefault(int(row["trial"]), []).append(row)
    if len(grouped) != 24:
        raise ValueError("Missing experiment")
    print("jobs,mode,delay_index,probe,first_ms,all_ms,p50_ms,p95_ms,jobs_s,commits,bytes_per_job,peak_receiver,fast_commit_ms,fast_received_ms,fast_next_ms")
    for (count, mode, affected, probe), trials in sorted(grouped.items()):
        if set(trials) != set(range(1, 7)):
            raise ValueError("Expected six rounds")
        first, total, peak, commits, allocations, waits = [], [], [], [], [], []
        fast_commit, fast_received, fast_next = [], [], []
        for trial in trials.values():
            if sorted(int(r["device"]) for r in trial) != list(range(count)):
                raise ValueError("Missing or duplicate receipt")
            received = [float(r["received_us"]) / 1000 for r in trial]
            first.append(min(received))
            waits.extend(received)
            total.append(max(received))
            peak.append(int(trial[0]["peak"]))
            commits.append(int(trial[0]["commits"]))
            allocations.append(int(trial[0]["bytes"]) / count)
            fast = next(r for r in trial if int(r["device"]) == (1 if affected == 0 else 0))
            fast_commit.append(float(fast["commit_us"]) / 1000)
            fast_received.append(float(fast["received_us"]) / 1000)
            fast_next.append(float(fast["next_admitted_us"]) / 1000)
        p95 = sorted(waits)[ceil(.95 * len(waits)) - 1]
        # Probe data includes one more job. Do not mix these rows into throughput comparisons.
        timing = [""] * 8 if probe else [
            f"{median(first):.2f}", f"{median(total):.2f}", f"{median(waits):.2f}", f"{p95:.2f}",
            f"{median(count * 1000 / t for t in total):.1f}", int(median(commits)), f"{median(allocations):.0f}", max(peak)]
        print(count, mode, affected, probe, *timing, f"{median(fast_commit):.2f}",
              f"{median(fast_received):.2f}", f"{median(fast_next):.2f}" if probe else "", sep=",")


if __name__ == "__main__":
    summarize(sys.argv[1])
