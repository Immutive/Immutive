"""Rebuild the beta.6 to beta.7 table from the original two JSON files."""
import csv
import json
from collections import Counter
from pathlib import Path
import sys

verified = Path(sys.argv[1])
key = ["Project", "File", "Line", "Column", "Method"]

def read(name):
    report = json.loads((verified / name).read_bytes())
    rows = {tuple(m[k] for k in key): m for m in report["Methods"]}
    assert len(rows) == report["Total"] == 1968
    assert Counter(m["Diagnostic"] for m in rows.values()) == {"clean":9, "PURE002":15, "PURE003":1944}
    return report["SourceTextSha256"], rows

old, left = read("baseline-census.json")
new, right = read("census.json")
assert old == new and left.keys() == right.keys()
assert all(left[k]["Diagnostic"] == right[k]["Diagnostic"] for k in left)
with Path(__file__).with_name("beta7-corrected.csv").open("w", encoding="utf-8-sig", newline="") as stream:
    out = csv.writer(stream, lineterminator="\n")
    out.writerow(key + ["ReturnType", "beta.6", "beta.7", "Reason", "Message"])
    for k in sorted(left):
        m = right[k]
        out.writerow([*k, m["Result"], left[k]["Diagnostic"], m["Diagnostic"], m["Reason"], m["Message"]])
