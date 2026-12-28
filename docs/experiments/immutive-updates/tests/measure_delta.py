"""Run seven independent measurements or summarize an archived CSV."""
import argparse
import csv
import io
import os
from pathlib import Path
from statistics import median
import subprocess
import sys

root = Path(__file__).resolve().parents[1]


def measure():
    for run in range(1, 8):
        data = subprocess.check_output(
            ["dotnet", "samples/Planning/bin/Release/net10.0/Planning.dll", "--compare-delta"],
            cwd=root, text=True, env=dict(os.environ, DOTNET_TieredCompilation="0", LC_ALL="C"))
        for row in csv.DictReader(io.StringIO(data), delimiter="\t"):
            yield {"run": str(run), **row}


def summarize(rows):
    samples = {}
    for row in rows:
        key = row["jobs"], row["scenario"], row["mode"]
        data = samples.setdefault(key, {})
        if row["run"] in data:
            raise ValueError(f"Repeated run for {key}")
        data[row["run"]] = row
    if len(samples) != 52 or any(set(data) != set("1234567") for data in samples.values()):
        raise ValueError("Expected 52 scenarios/modes per run and seven complete runs.")
    print("jobs scenario mode ns allocated_B retained_B vs_scan_B")
    for key, data in samples.items():
        values = []
        for field in ("ns", "allocated_B", "retained_B", "vs_scan_B"):
            numbers = [float(r[field]) for r in data.values() if r[field]]
            values.append(f"{median(numbers):.1f}" if numbers else "-")
        print(*key, *values)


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
    if args.raw:
        writer = csv.DictWriter(sys.stdout, list(rows[0]), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
    else:
        summarize(rows)
