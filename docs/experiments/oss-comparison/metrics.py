"""Aggregate counts from local TRX without exporting upstream tests or messages."""
from pathlib import Path
from xml.etree import ElementTree as ET
from collections import Counter
import argparse
import csv
import sys
from ujudge.score_main import RETIRED, NEW, INDEPENDENT

def classify(pr, kind, case, fixture, base):
    method = case.split("(", 1)[0].split(".")[-1]
    if pr == 23127:
        if fixture in ("PilotAcceptance", "PilotAcceptanceRoute"):
            return "independent"
        if (kind == "UnitTests" and fixture in ("DistributedJobServiceTests",
                                               "ScheduledPublishingSettingsValidatorTests")
                or method.startswith(("Period_And_AlignToClock", "TryTakeRunnableAsync_AlignedJob"))):
            return "added"
    elif method.startswith("Independent501_"):
        return "independent"
    elif pr == 23834 and base and (method in RETIRED or method in NEW[pr]):
        return "retired-or-replaced"
    elif method in NEW[pr]:
        return "replaced" if pr == 23834 else "added"
    return "existing"

# Unit and integration discovery at each pinned parent, then after staging.
EXPECTED = {
    23127: ((2, 11), (57, 13)),
    23834: ((31,), (27,)),
    23967: ((42, 47), (44, 53)),
    24441: ((7, 15), (9, 17)),
}


def summarize(folder, pr, base, cases=None):
    seen, totals = set(), Counter()
    for kind, total in zip(("UnitTests", "Integration"), EXPECTED[pr][int(not base)]):
        tree = ET.parse(folder / (kind + ".trx"))
        tests = {row.get("id"): row.find("{*}TestMethod").get("className").split(".")[-1]
                 for row in tree.findall(".//{*}UnitTest")}
        counts = Counter()
        for item in tree.findall(".//{*}UnitTestResult"):
            identity = item.get("testId")
            if identity in seen:
                raise ValueError(f"Duplicate result in {folder}")
            seen.add(identity)
            group = classify(pr, kind, item.get("testName"), tests[identity], base)
            if cases is not None:
                cases[kind, tests[identity], item.get("testName")] += 1
            counts[group, item.get("outcome")] += 1
            totals[group] += 1
        if sum(counts.values()) != total or len(tests) != total:
            raise ValueError(f"Check discovery for {folder} {kind}: expected {total}, got {counts}")
        for (group, outcome), count in sorted(counts.items()):
            yield kind, group, outcome, count
    if not base:
        expected = {23127: 29, **INDEPENDENT}[pr]
        added = 28 if pr == 23127 else len(NEW[pr])
        if totals["independent"] != expected or totals["added"] + totals["replaced"] != added:
            raise ValueError(f"Incomplete run for {folder}: {totals}")

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--repair", action="store_true", help="also check the single resubmission")
    args = parser.parse_args()
    root = args.root
    rows = []
    for pr, label in ((23127, "first"), (23834, "u09"), (23967, "u10"), (24441, "u11")):
        reference = Counter()
        variants = ["base", "R", "A", "B"]
        if args.repair and pr == 23967:
            variants.append("A2")
        for variant in variants:
            folder = root / f"{label}.{variant}"
            cases = Counter()
            for row in summarize(folder, pr, variant == "base", cases):
                rows.append([pr, variant, *row])
            if variant == "R":
                reference = cases
            elif variant != "base" and cases != reference:
                raise ValueError(f"Different test list for {folder}")
    output = csv.writer(sys.stdout, lineterminator="\n")
    output.writerow(["pr", "variant", "suite", "origin", "outcome", "tests"])
    output.writerows(rows)
