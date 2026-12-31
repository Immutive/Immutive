"""Validate complete trial sets and derive timing, heap and process medians."""
import csv
from pathlib import Path
from statistics import median
import sys

root = Path(sys.argv[1] if len(sys.argv) == 2 else "data")
arms = ("Off", "Locked", "Strong", "Weak")
tests = ("price", "priceHot", "priceFar", "priceLong", "priceReset",
         "plan", "planFew", "planFar", "planLong", "planReset")
process_tests = ("priceFar", "planFew")


def read(kind, v, names, trials):
    rows = {}
    path = root / f"{kind}-{v}.csv"
    with path.open(encoding="utf-8") as data:
        for row in csv.DictReader(data):
            key = row["test"], row["arm"], int(row["trial"])
            if key in rows or not row["runtime"].startswith(f"{v}."):
                raise ValueError(f"Duplicate row or wrong runtime in {path}: {key}")
            rows[key] = row
    if set(rows) != {(t, a, i) for t in names for a in arms for i in range(trials)}:
        raise ValueError(f"Incomplete data: {path}")
    return rows


def values(batch, column):
    return [float(row[column]) for row in batch]


def mid(batch, column):
    return round(median(values(batch, column)), 4)


writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow("net,test,arm,ns,p95ns,ratioToLocked,fasterThanLocked,Bop,g0,g1,g2,pauseUs,"
                "parents,children,bothB,outputB,releaseB,handleDelta,allocatorDeltaB,"
                "committedDeltaB,rssDeltaB,peakB,peakDeltaB".split(","))
for v in (10, 11):
    times = read("time", v, tests, 20)
    heap = read("heap", v, tests, 4)
    process = read("process", v, process_tests, 3)
    for test in tests:
        for arm in arms:
            timed = [times[test, arm, i] for i in range(20)]
            held = [heap[test, arm, i] for i in range(4)]
            ns = values(timed, "nsOp")
            ratio = [x / float(times[test, "Locked", i]["nsOp"]) for i, x in enumerate(ns)]
            for row in held:
                if arm != "Off":
                    control = heap[test, "Locked", int(row["trial"])]
                    for field in ("parentsLive", "childrenLive"):
                        if row[field] != control[field]:
                            raise ValueError(f"Different live representatives: {row}")
            native = [""] * 6
            if test in process_tests:
                run = [process[test, arm, i] for i in range(3)]
                def delta(field):
                    return median(int(r["end" + field]) - int(r["start" + field]) for r in run)
                native = [delta("Handles"), delta("Native"), delta("Committed"), delta("Rss"),
                          mid(run, "endPeak"), delta("Peak")]
            writer.writerow([v, test, arm, mid(timed, "nsOp"), sorted(ns)[18],
                             round(median(ratio), 4), sum(x < 1 for x in ratio),
                             mid(timed, "bytesOp"),
                             *(int(sum(values(timed, c))) for c in ("g0", "g1", "g2")),
                             round(sum(values(timed, "pauseUs")), 1),
                             *(mid(held, c) for c in ("parentsLive", "childrenLive", "bothB", "outputB", "releasedB")),
                             *native])
