"""Aggregate counts from local TRX without exporting upstream tests or messages."""
from pathlib import Path
from xml.etree import ElementTree as ET
from collections import Counter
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

def summarize(folder, pr, base):
    seen, totals = set(), Counter()
    for kind in (["UnitTests"] if pr == 23834 else ["UnitTests", "Integration"]):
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
            counts[group, item.get("outcome")] += 1
            totals[group] += 1
        if not counts:
            raise ValueError(f"Empty run for {folder} {kind}")
        for (group, outcome), count in sorted(counts.items()):
            yield kind, group, outcome, count
    if not base:
        expected = {23127: 29, **INDEPENDENT}[pr]
        added = 28 if pr == 23127 else len(NEW[pr])
        if totals["independent"] != expected or totals["added"] + totals["replaced"] != added:
            raise ValueError(f"Incomplete run for {folder}: {totals}")

if __name__ == "__main__":
    root = Path(sys.argv[1])
    output = csv.writer(sys.stdout, lineterminator="\n")
    output.writerow(["pr", "variant", "suite", "origin", "outcome", "tests"])
    for pr, label in ((23127, "first"), (23834, "u09"), (23967, "u10"), (24441, "u11")):
        for variant in ("base", "R", "A", "B"):
            folder = root / f"{label}.{variant}"
            for row in summarize(folder, pr, variant == "base"):
                output.writerow([pr, variant, *row])
