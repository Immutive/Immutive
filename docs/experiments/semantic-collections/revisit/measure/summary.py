import csv
from pathlib import Path
from statistics import median

for version in (10, 11):
    with (Path(__file__).parent / f"measure-{version}.csv").open() as f:
        rows = list(csv.DictReader(f))
    assert len(rows) == 160
    for source in ("frames", "events"):
        for edits in ("0", "1"):
            pair = [r for r in rows if r["source"] == source and r["edits"] == edits]
            assert len(pair) == 40 and len({r["checksum"] for r in pair}) == 1
            for method in ("hand", "axis"):
                samples = [r for r in pair if r["method"] == method]
                assert sorted(int(r["trial"]) for r in samples) == list(range(20))
                ns = median(float(r["ns"]) for r in samples)
                size = median(int(r["allocated"]) for r in samples)
                print(version, source, edits, method, f"{ns:.1f} ns", f"{size:.0f} B")
