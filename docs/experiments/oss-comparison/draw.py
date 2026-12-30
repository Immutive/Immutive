"""Reproduce the draw from the frozen eligibility decisions, without replacement edits."""
import csv
import random
from pathlib import Path

repos = ("umbraco/Umbraco-CMS", "microsoft/PowerToys")
with Path(__file__).with_name("population.csv").open(encoding="utf-8", newline="") as source:
    rows = list(csv.DictReader(source))
rng = random.Random(20261230)
print("repository,month,eligible,index0,number")
for repo in repos:
    for month in ("2026-09", "2026-10", "2026-11"):
        ids = sorted(int(r["number"]) for r in rows
                     if r["repository"] == repo and r["merged_at"][:7] == month and r["eligible"] == "1")
        if len(ids) != len(set(ids)):
            raise ValueError((repo, month))
        index = rng.randrange(len(ids)) if ids else None
        print(repo, month, len(ids), index if ids else "", ids[index] if ids else "", sep=",")
