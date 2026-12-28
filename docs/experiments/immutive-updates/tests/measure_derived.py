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
workloads = {
    "snapshot": ("--compare-derived", ",", ("Linq", "Derived", "Hand"),
                 "capture parent memo workers end same_value rebuild versions16"),
    "grid": ("--compare-derived-grid", "\t", ("DerivedTree", "Derived", "ParentHand"),
             "first55 warm55 warm40 warm25 warm9 repair40 worker commit_next retention"),
}
fields = ["run", "workload", "scenario", "mode", "ns", "allocated_B", "retained_B"]


def measure():
    for run in range(1, 8):
        for name, (option, delimiter, _, _) in workloads.items():
            data = subprocess.check_output(
                ["dotnet", "samples/Planning/bin/Release/net10.0/Planning.dll", option],
                cwd=root, text=True, env=dict(os.environ, DOTNET_TieredCompilation="0", LC_ALL="C"))
            for row in csv.DictReader(io.StringIO(data), delimiter=delimiter):
                yield {"run": str(run), "workload": name, **{k: row.get(k, "") for k in fields[2:]}}


def summarize(rows):
    expected = {(w, s, m) for w, (_, _, modes, scenarios) in workloads.items()
                for s in scenarios.split() for m in modes}
    samples = {}
    for row in rows:
        key = row["workload"], row["scenario"], row["mode"]
        group = samples.setdefault(key, {})
        if row["run"] in group:
            raise ValueError(f"Repeated run for {key}")
        group[row["run"]] = row
    if set(samples) != expected or any(set(group) != set("1234567") for group in samples.values()):
        raise ValueError("Expected seven complete runs of each scenario and mode.")
    for key, group in samples.items():
        values = []
        for field in fields[4:]:
            if (field == "retained_B") == (key[1] == "retention"):
                values.append(f"{median(float(r[field]) for r in group.values()):.1f}")
            else:
                values.append("-")
        yield [*key, *values]


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("csv", nargs="?", type=Path, help="Analyze a previous run instead of measuring.")
    parser.add_argument("--raw", action="store_true", help="Emit per-process CSV to stdout.")
    args = parser.parse_args()
    if args.csv:
        with args.csv.open(newline="", encoding="utf-8") as data:
            rows = list(csv.DictReader(data))
    else:
        rows = list(measure())
    summary = list(summarize(rows))
    if args.raw:
        writer = csv.DictWriter(sys.stdout, fields, lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
    else:
        print(*fields[1:])
        for sample in summary:
            print(*sample)
