"""Medians of absolute samples and paired ratios, never ratios of medians."""
from csv import DictReader
from sys import argv
from statistics import median

with open(argv[1] if len(argv) > 1 else "results.csv") as f:
    rows = list(DictReader(f))
assert len(rows) == 72
for m, p, n in [(2,2,2), (64,4,64), (256,16,8), (256,16,256)]:
    print(m, p, n)
    data = {}
    for method in ("Current", "Shared", "Hand"):
        samples = [row for row in rows if row["method"] == method and
                   (int(row["machines"]), int(row["products"]), int(row["selected"])) == (m, p, n)]
        assert [row["trial"] for row in samples] == list("012345")
        data[method] = {k: [float(s[k]) for s in samples] for k in list(rows[0])[5:]}
        print(method, " ".join(f"{k}={median(v):.3f}" for k,v in data[method].items()))
    for key in ["paste", "total"]:
        for method, reference in [("Shared","Current"), ("Shared","Hand"), ("Current","Hand")]:
            ratios = [a/b for a,b in zip(data[method][key], data[reference][key])]
            print(f"{key} {method}/{reference}: {median(ratios):.3f} [{min(ratios):.3f},{max(ratios):.3f}]")
