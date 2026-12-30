"""Collect application measurements, alternating the version that runs first."""
import subprocess
from pathlib import Path
import sys

driver = Path(__file__).resolve().parent / "Apps/run.py"
print("order,mode,case,checksum,median_us,low_us,high_us,allocated_bytes")
seen = {}
for order in (["baseline", "candidate"], ["candidate", "baseline"]):
    rows = subprocess.check_output([sys.executable, "-B", driver, *sys.argv[1:], "--measure", *order], text=True)
    for row in rows.splitlines():
        name, case, answer, *values = row.split()
        if seen.setdefault(case, answer) != answer:
            raise ValueError(f"Different results for {case}")
        print(order[0], name, case, answer, *values, sep=",")
