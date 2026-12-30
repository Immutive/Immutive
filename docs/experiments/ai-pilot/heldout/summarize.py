"""Recompute the aggregate from anonymized measurements without disclosing held-out inputs."""
import csv
import itertools
from pathlib import Path
from statistics import median

with Path(__file__).with_name("trials.csv").open() as file:
    rows = list(csv.DictReader(file))
cells = {(r["task"], r["arm"], int(r["block"])) for r in rows}
if len(rows) != 40 or len({r["id"] for r in rows}) != 40 or cells != set(itertools.product("OF", "ABCD", range(1, 6))):
    raise ValueError("Incomplete assignment")

def total(group, column):
    return sum(int(r[column]) for r in group)

def med(group, *columns):
    return round(median(sum(float(r[k]) for k in columns) for r in group), 3)

for stage in ["initial", "changed", "broken", "repair", "extra"]:
    key = stage + "_errors"
    print(stage, "passed", sum(int(r[key]) == 0 for r in rows),
          "cases", total(rows, stage+"_n"), "errors", total(rows, key))
for task in "OF":
    group = [r for r in rows if r["task"] == task]
    print("fault", task, {k: total(group, k) for k in rows[0] if k.startswith("fault_")})
print("task arm n optional_builds failed_checks compares initial_s total_s builds_s all_builds_s lines spec_regions spec_lines repair_regions repair_lines ns bytes")
builds = ["initial_build_s", "changed_build_s", "repair_build_s"]
for task in ["both", "O", "F"]:
    for arm in "ABCD":
        g = [r for r in rows if r["arm"] == arm and task in ["both", r["task"]]]
        print(task, arm, len(g), *(total(g, k) for k in ["extra_builds", "failed_checks", "compared"]),
              med(g, "initial_end_s"), med(g, "repair_end_s"), med(g, *builds), med(g, *builds, "extra_build_s"),
              *(med(g, k) for k in ["init_lines", "spec_regions", "spec_lines", "repair_regions", "repair_lines", "ns", "bytes"]))
