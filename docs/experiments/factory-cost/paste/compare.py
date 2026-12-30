"""Collect ABBA process runs or summarize the preserved CSV."""
import csv
from pathlib import Path
from statistics import median
import sys

data = Path("rows.csv")
if len(sys.argv) == 2 and Path(sys.argv[1]).is_file():
    data = Path(sys.argv[1])
elif len(sys.argv) == 2:
    folder = Path(sys.argv[1])
    data = folder / "rows.csv"
    with data.open("w") as output:
        for i, version in enumerate(["before", "after", "after", "before"]):
            with (folder / f"{i}.log").open() as log:
                if not log.readline().startswith("PASS 203 grid"):
                    raise ValueError("Missing grid acceptance checks")
                header = log.readline()
                if i == 0:
                    output.write("version,process," + header)
                for line in log:
                    output.write(f"{version},{i}," + line)

with data.open() as f:
    samples = list(csv.DictReader(f))
if len(samples) != 48:
    raise ValueError("Expected 4 workloads x 4 processes x 3 measured trials")
for m, p, n in [(2, 2, 2), (64, 4, 64), (256, 16, 8), (256, 16, 256)]:
    print(m, p, n)
    values = {}
    for version in ["before", "after"]:
        rows = [r for r in samples if r["version"] == version and r["method"] == "Current"
                and (int(r["machines"]), int(r["products"]), int(r["selected"])) == (m, p, n)]
        if [r["trial"] for r in rows] != list("012012"):
            raise ValueError(f"Wrong trial order in {version} for {m}/{p}/{n}")
        values[version] = {k: [float(r[k]) for r in rows]
                           for k in ["schema", "schemaB", "paste", "pasteB", "render", "total"]}
        print(version, " ".join(f"{k}={median(v):.3f}" for k, v in values[version].items()))
    for key in values["before"]:
        ratios = [b / a for a, b in zip(values["before"][key], values["after"][key])]
        print(f"{key} after/before {median(ratios):.3f} [{min(ratios):.3f},{max(ratios):.3f}]")
