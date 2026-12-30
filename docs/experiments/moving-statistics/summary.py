"""Report medians of the fixed repeated runs without pooling workloads."""
import csv, itertools, statistics
from pathlib import Path
root = Path(__file__).parent/"results"
for group in "initial final control0 control3 nodes nodes-after combined-perf keys keys-after keys-final".split():
    with (root/(group+".csv")).open() as f:
        data = list(csv.DictReader(f))
    cols = list(data[0])
    ids = (["shape"] if "shape" in cols else ["width","method","operation"] if "method" in cols else ["width","operation","arm"])
    key = lambda row: tuple(row[k] for k in ids)
    metrics = [x for x in cols if x not in ids+["round","n"]]
    with (root/(group+"-medians.csv")).open("w") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(ids+metrics)
        for values, rows in itertools.groupby(sorted(data,key=key),key=key):
            rows = list(rows)
            assert len(rows)==(5 if "shape" in cols else 4)
            w.writerow([*values,*[round(statistics.median(float(r[m]) for r in rows),2) if rows[0][m] else "" for m in metrics]])
