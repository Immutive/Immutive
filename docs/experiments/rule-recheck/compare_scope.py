"""Isolate information supplied by the editing session, for both suites."""
from collections import defaultdict
import csv
import sys
from pathlib import Path

audit = {(row["app"], row["case"], row["rule"]): row
         for row in csv.DictReader(Path(sys.argv[1]).open())}
cases = defaultdict(lambda: [0, 0, 0, 0])
mode = None
for line in Path(sys.argv[2]).read_text().splitlines():
    if line.startswith("run "):
        _, app, mode = line.split()
    if mode != "exact" or not line.startswith("audit "):
        continue
    _, case, rule, requests, skips, failed, scoped, blocked = line.split()
    if case == "setup":
        continue
    row = audit.pop((app, case, rule))
    if (requests != row["requested"] or failed != row["failed"] or
            scoped != "0" or blocked != "0" or not 0 <= int(skips) <= int(requests)):
        raise ValueError(line)
    for i, x in enumerate((requests, skips, row["exact_skipped"], row["blocked"])):
        cases[app + "-checks" if case == "suite" else case][i] += int(x)
if audit:
    raise ValueError("Not all cases ran")
writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow(["operation", "requested", "thread_only", "with_session", "blocked"])
for name, counts in cases.items():
    writer.writerow([name, *counts])
