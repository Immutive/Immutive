"""Measure both prepared snapshots and complete grid submits, or summarize an archived run."""
import argparse
import csv
import io
import os
from pathlib import Path
from statistics import median
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
original = {
    "snapshot": ("--compare-derived", ",", ("Linq", "Derived", "Hand"),
                 "capture parent memo workers end same_value rebuild versions16"),
    "grid": ("--compare-derived-grid", "\t", ("DerivedTree", "Derived", "ParentHand"),
             "first55 warm55 warm40 warm25 warm9 repair40 worker commit_next retention"),
}
compact = {
    "snapshot": ("--compare-compact-snapshot", ",", ("Full", "Compact", "Hand"),
                 "capture parent worker memo remove_max rebuild retention"),
    "grid": ("--compare-compact", ",", ("Derived", "Compact", "ParentHand"),
             "first55 first_worker worker_then55 prepare warm55 warm40 warm25 warm9 repair40 worker "
             "commit_next retention retention_worker"),
}
metrics = ["ns", "allocated_B", "retained_B"]
extra = {"snapshot": ["report"], "grid": ["worker_local", "spread25"]}


def measure(workloads, fields):
    for run in range(1, 8):
        for name, (option, delimiter, _, _) in workloads.items():
            data = subprocess.check_output(
                ["dotnet", "samples/Planning/bin/Release/net10.0/Planning.dll", option],
                cwd=root, text=True, env=dict(os.environ, DOTNET_TieredCompilation="0", LC_ALL="C"))
            for row in csv.DictReader(io.StringIO(data), delimiter=delimiter):
                yield {"run": str(run), "workload": name, **{k: row.get(k, "") for k in fields[2:]}}


def summarize(rows, workloads, first_run=False):
    sizes = [("8",), ("128",)] if workloads is compact else [()]
    expected = {(w, *size, s, m) for w, (_, _, modes, scenarios) in workloads.items()
                for size in sizes for s in scenarios.split() for m in modes}
    if workloads is compact and not first_run:
        expected.update((w, *size, s, m) for w, (_, _, modes, _) in workloads.items()
                        for size in sizes for s in extra[w] for m in modes)
    samples = {}
    for row in rows:
        size = (row["teams"],) if workloads is compact else ()
        key = row["workload"], *size, row["scenario"], row["mode"]
        group = samples.setdefault(key, {})
        if row["run"] in group:
            raise ValueError(f"Repeated run for {key}")
        group[row["run"]] = row
    if set(samples) != expected or any(set(group) != set("1234567") for group in samples.values()):
        raise ValueError("Expected seven complete runs of each scenario and mode.")
    for key, group in samples.items():
        values = []
        for field in metrics:
            if (field == "retained_B") == key[-2].startswith("retention"):
                values.append(f"{median(float(r[field]) for r in group.values()):.1f}")
            else:
                values.append("-")
        yield [*key, *values]


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("csv", nargs="?", type=Path, help="Analyze a previous run instead of measuring.")
    parser.add_argument("--raw", action="store_true", help="Emit per-process CSV to stdout.")
    parser.add_argument("--compact", action="store_true", help="Compare compact caches for 8 and 128 teams.")
    args = parser.parse_args()
    if args.csv:
        with args.csv.open(newline="", encoding="utf-8") as data:
            reader = csv.DictReader(data)
            args.compact |= "teams" in (reader.fieldnames or [])
            rows = list(reader)
    workloads = compact if args.compact else original
    fields = ["run", "workload"] + (["teams"] if args.compact else []) + ["scenario", "mode", *metrics]
    if not args.csv:
        rows = list(measure(workloads, fields))
    # Only the first archived compact run predates the three extra probes.
    first_run = args.csv and not any(r["scenario"] in extra.get(r["workload"], []) for r in rows)
    summary = list(summarize(rows, workloads, first_run))
    if args.raw:
        writer = csv.DictWriter(sys.stdout, fields, lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
    else:
        print(*fields[1:])
        for sample in summary:
            print(*sample)
