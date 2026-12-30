"""Verify alternating pairs and aggregate IndexedCost --measure CSV from one run."""
import csv
from pathlib import Path
from statistics import median
import sys


def summarize(path):
    with path.open(newline="", encoding="utf-8") as source:
        rows = list(csv.DictReader(source))
    if len(rows) != 48:
        raise ValueError("Expected eight pairs in each of three cases")
    data = {(r["case"], int(r["pair"]), r["runner"]): r for r in rows}
    out = csv.writer(sys.stdout, lineterminator="\n")
    out.writerow(["case", "pairs", "phase", "hand_us", "api_us", "paired_ratio", "hand_B", "api_B",
                  "hand_db_B", "api_db_B", "hand_witness_B", "api_witness_B"])
    for case in ("Confirm", "Lost", "Review"):
        pairs = [(data[case, i, "hand"], data[case, i, "api"]) for i in range(1, 9)]
        count = 1 if case == "Review" else 16
        for i, pair in enumerate(pairs, 1):
            for j, row in enumerate(pair):
                expected = dict(position=1 + (i + j) % 2, jobs=count, effects=count,
                                attempts=count * (2 if case == "Lost" else 1),
                                head_cas=2 * count, witness_cas=2 * count, commits=2 * count,
                                receipts=0 if case == "Review" else count)
                if any(int(row[k]) != n for k, n in expected.items()):
                    raise ValueError(f"Unexpected counts or order at {case}, pair {i}")

        def medians(column):
            return [round(median(float(pair[j][column]) for pair in pairs), 3) for j in range(2)]

        for phase in ("execute", "reopen", "lookup"):
            suffix = "" if phase == "reopen" else "_per_job"
            time = phase + "_us" + suffix
            ratio = median(float(api[time]) / float(hand[time]) for hand, api in pairs)
            out.writerow([case, len(pairs), phase + suffix, *medians(time), round(ratio, 3),
                          *medians(phase + "_B" + suffix), *medians("db_B"), *medians("witness_B")])


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 -B summarize.py <indexed-cost.csv>")
    summarize(Path(sys.argv[1]))
