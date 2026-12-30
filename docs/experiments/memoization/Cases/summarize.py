"""Validate paired replays and heap trials. Run from the study directory."""
from collections import defaultdict
from pathlib import Path
import csv
from statistics import median, variance
import sys

data = Path(sys.argv[1] if len(sys.argv) > 1 else "data")


def paired(runtime, out):
    groups = defaultdict(dict)
    with (data / f"cases-{runtime}.csv").open() as f:
        for row in csv.DictReader(f):
            key = row["scenario"], row["method"]
            trial = int(row["round"])
            assert trial not in groups[key]
            groups[key][trial] = row
    assert len(groups) == 104, len(groups)
    baseline = {}
    for (scenario, method), group in groups.items():
        assert sorted(group) == list(range(20))
        base = baseline.setdefault(scenario, group)
        values = [float(group[i]["ns_op"]) for i in range(20)]
        ratio = [value / float(base[i]["ns_op"]) for i, value in enumerate(values)]
        assert all(group[i]["checksum"] == base[i]["checksum"] for i in range(20))
        out.writerow([runtime, scenario, method, group[0]["operations"], round(median(values), 3),
                      sorted(values)[18], round(variance(values), 3), round(median(ratio), 4),
                      sum(r < 1 for r in ratio), round(median(float(row["B_op"]) for row in group.values()), 3),
                      *(sum(int(row[k]) for row in group.values()) for k in ("gen0", "gen1", "gen2"))])


def heap(runtime, out):
    groups = defaultdict(list)
    with (data / f"heap-{runtime}.csv").open() as f:
        for row in csv.DictReader(f):
            groups[tuple(row[k] for k in ("kind", "keys", "keyBytes", "resultBytes"))].append(row)
    assert len(groups) == 40
    for key, group in groups.items():
        assert sorted(int(row["trial"]) for row in group) == [1, 2, 3, 4, 5]
        out.writerow([runtime, *key,
                      *(median(int(row[k]) for row in group) for k in ("inputsB", "filledB", "idleB", "fillAllocB")),
                      *(sum(int(row[k]) for row in group) for k in ("g0", "g1", "g2"))])


if __name__ == '__main__':
    for name, header, run in [
        ("cases", "net scenario method n p50Ns p95Ns varianceNs2 medianRatio faster p50B g0 g1 g2", paired),
        ("heap", "net kind keys keyBytes resultBytes inputsB filledB idleB fillAllocB g0 g1 g2", heap),
    ]:
        if name == "heap" and "--cases-only" in sys.argv:
            continue
        with (data / (name + "-summary.csv")).open("w") as f:
            writer = csv.writer(f, lineterminator="\n")
            writer.writerow(header.split())
            for version in (10, 11):
                run(version, writer)
