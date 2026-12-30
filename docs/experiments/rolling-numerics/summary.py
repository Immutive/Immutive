"""Usage: python3 summary.py <folder containing accuracy.csv, times.csv and history.csv> first|follow"""
import csv
import itertools
import statistics
import sys
from collections import defaultdict
from pathlib import Path

path = Path(sys.argv[1])
if sys.argv[2] not in ("first", "follow"):
    raise ValueError("first or follow")
initial = sys.argv[2] == "first"

def rows(name):
    with (path/(name+".csv")).open() as f:
        yield from csv.DictReader(f)

def output(name, header, entries):
    with (path/(name+".csv")).open("w") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(header.split())
        writer.writerows(entries)

def verify_candidates(name, required):
    counts = defaultdict(int)
    for row in rows(name):
        arm = row["arm"]
        if arm in required and row["status"] != "missing":
            if row["status"] != "pass" or row["outputs"] != row["expected"]:
                raise ValueError(f"{name}: {arm} / {row['case']}")
            counts[arm] += int(row["outputs"])
    if counts != required:
        raise ValueError(f"{name}: {dict(counts)} != {required}")

verify_candidates("accuracy", {"real":24914, "tick":1029})
if (path/"stress.csv").exists():
    verify_candidates("stress", {"real":223273, "tick":145416})

def totals():
    by_arm = defaultdict(list)
    for row in rows("accuracy"):
        if row["status"] != "missing":
            by_arm[row["arm"]].append(row)
    for arm, group in sorted(by_arm.items()):
        n, bad, negative = (sum(int(r[k]) for r in group)
                            for k in ("outputs","errors","negative_variance"))
        if n != (1029 if arm=="tick" else 24914):
            raise ValueError("incomplete: "+arm)
        special = sum(int(v) for r in group for k,v in r.items() if k.endswith("_special_errors"))
        yield [arm,n,n-bad,bad,negative,special]

def summarize(history):
    groups = defaultdict(list)
    field = "stride" if history else "pattern"
    for r in rows("history" if history else "times"):
        groups[(r["arm"],int(r["width"]),r[field])].append(r)
    expected = (set(itertools.product(("copy","standard","value"), (16,512,4096), ("1","64")))
                if history else {(a,w,p) for a in ("math","accord","quanta","original","real","tick")
                    for w in (16,512,4096,65536) for p in ("varied","rising","wide")
                    if (a in ("real","tick") or (initial and w!=65536))
                    and (p!="wide" or (a=="real" and not initial))})
    if set(groups)!=expected:
        raise ValueError("missing or unexpected conditions: "+str(set(groups)^expected))
    for key, group in sorted(groups.items()):
        if sorted(r['round'] for r in group)!=list("0123"):
            raise ValueError(str(key))
        def med(k):
            return round(statistics.median(float(r[k]) for r in group),3)
        stats = [med("mean_ns")]
        if not history:
            stats.extend([med("p99_ns"),max(int(float(r["max_ns"])) for r in group), med("create_B")])
        yield [*key,*stats,med("update_B"),med("live_B")]

output("accuracy-summary","arm outputs pass errors negative special_fields",totals())
output("time-summary","arm width pattern mean_ns p99_ns max_ns create_B update_B live_B",summarize(False))
output("history-summary","arm width stride mean_ns update_B live_B",summarize(True))
