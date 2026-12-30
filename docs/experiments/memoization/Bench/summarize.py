"""Validate complete paired runs and write one summary row per workload and arm."""
import argparse
import csv
import sys
from collections import defaultdict
from statistics import median, variance

KEY = "runtime case reusePct passes keys keyChars resultChars threads".split()
ARMS = "Direct Field Cwt Lazy Hand Identity Value128 Strong Weak".split()


def read(path):
    groups = defaultdict(dict)
    with open(path, encoding="utf-8") as data:
        for row in csv.DictReader(data):
            key = tuple(row[k] for k in KEY)
            index = row["arm"], int(row["trial"])
            if index in groups[key]:
                raise ValueError(f"{path}: duplicate {key} {index}")
            groups[key][index] = row
    if len(groups) != 53 or len({k[0] for k in groups}) != 1:
        raise ValueError(f"{path}: expected 53 cases from one runtime")
    return groups


def summarize(path, out):
    for key, rows in read(path).items():
        if set(rows) != {(arm, trial) for arm in ARMS for trial in range(20)}:
            raise ValueError(f"{path}: incomplete trials {key}")
        if len({(r["n"], r["checksum"]) for r in rows.values()}) != 1:
            raise ValueError(f"{path}: checksum or count mismatch {key}")
        for trial in range(20):
            if {int(rows[a, trial]["order"]) for a in ARMS} != set(range(9)):
                raise ValueError(f"{path}: bad order {key} {trial}")
        for arm in ARMS:
            samples = [rows[arm, trial] for trial in range(20)]
            for r in samples:
                n, evaluated, saved = (int(r[c]) for c in ("n", "evaluations", "saved"))
                failure = r["case"] == "failure"
                if (int(r["errors"]) != (n if failure else 0) or evaluated + saved != n
                        or not 0 <= evaluated <= n or (arm == "Direct" and saved)
                        or (failure and evaluated != (1 if arm == "Lazy" else n))):
                    raise ValueError(f"{path}: bad counts {r}")
            ns = [float(r["nsPerOp"]) for r in samples]
            ratios = [t / float(rows["Direct", i]["nsPerOp"]) for i, t in enumerate(ns)]
            out.writerow([*key, arm, n, median(ns), sorted(ns)[18], round(variance(ns), 4),
                          round(median(ratios), 5), sum(x < 1 for x in ratios),
                          median(float(r["bytesPerOp"]) for r in samples),
                          median(int(r["evaluations"]) for r in samples),
                          *(sum(int(r[c]) for r in samples) for c in ("gen0", "gen1", "gen2")),
                          round(sum(float(r["pauseUs"]) for r in samples), 1)])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", nargs="+")
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow([*KEY, "arm", "n", "p50Ns", "p95Ns", "sampleVarianceNs2",
                     "p50RatioToDirect", "fasterTrials", "p50Bytes", "p50Evaluations",
                     "totalGen0", "totalGen1", "totalGen2", "totalPauseUs"])
    for source in parser.parse_args().csv:
        summarize(source, writer)
