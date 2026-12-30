"""Index the 91 new findings to their checked source lines (rc.2 sources only)."""
from pathlib import Path
from collections import Counter
import csv
import json
import sys

data, frozen = map(Path, sys.argv[1:])
out = Path(__file__).resolve().parent
before, after = (json.loads((data / f"{tag}-clean.json").read_bytes()) for tag in ("old", "final"))
assert before["SourceTextSha256"] == after["SourceTextSha256"]
fields = ["Project", "File", "Line", "Column", "Method"]
changes = []
for a, b in zip(before["Methods"], after["Methods"], strict=True):
    assert all(a[k] == b[k] for k in fields)
    if a["Diagnostic"] == b["Diagnostic"]:
        continue
    assert (a["Diagnostic"], b["Diagnostic"]) == ("PURE003", "PURE001")
    changes.append(b)
# Manual source inspection. Lines identify concrete operations, not necessarily diagnostic sites.
locations = [
    72,79,89,108,74,100,115,457,545,122,133,132,71,88,94,120,72,56,525,1298,
    44,125,171,180,372,414,17,60,309,228,18,21,44,61,68,71,87,119,133,131,
    140,154,64,106,34,32,310,226,24,33,56,63,100,129,181,48,67,148,178,199,
    207,140,200,62,68,72,14,472,14,361,521,75,85,101,114,87,93,100,103,112,
    154,162,165,48,41,33,112,117,107,64,399
]
counts = Counter()
with (out / "review.csv").open("w", encoding="utf-8-sig", newline="") as file:
    wr = csv.writer(file, lineterminator="\n")
    wr.writerow(["Id", *fields, "Reason", "Category", "Source", "SourceLine", "Code"])
    for idx, (m, line) in enumerate(zip(changes, locations, strict=True), 1):
        reason = m["Message"].split(". Pass")[0]
        source = m["File"] if idx not in (67, 69) else "products/StructuralView/src/StructuralView/StructureStyle.cs"
        excerpt = (frozen / source).read_text().splitlines()[line-1].strip()
        assert reason.split()[-1] in excerpt and " " in reason, (idx, reason, excerpt)
        category = ("culture" if " reads " in reason else
                    "ref" if idx in (13,14,15,16,20,22,23,24,27,84,85,86,90,91) else
                    "parameter" if idx in (4,18,32,47) else "receiver")
        counts[category] += 1
        wr.writerow([idx, *[m[k] for k in fields], reason, category, source, line, "'" + excerpt if excerpt.startswith(("=", "+", "-", "@")) else excerpt])
print(counts)
