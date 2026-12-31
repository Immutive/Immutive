"""Validate the shortened runs against #566 and print paired workload medians."""
import argparse
from collections import Counter, defaultdict
import csv
from pathlib import Path
from statistics import median

HERE = Path(__file__).resolve().parent
DATA = HERE.parent / "data"
BENCH = "case reusePct passes keys keyChars resultChars threads arm n".split()
CASES = "scenario method operations".split()


def read(path):
    with path.open(encoding="utf-8", newline="") as data:
        return list(csv.DictReader(data))


def focused(row):
    return row["reusePct"] == "100" and (row["case"] == "rate"
        or (row["case"] == "reload" and row["keys"] == "64"))


def confirm(folder):
    for v in (10, 11):
        for prefix, source, fields, repeats, count in (
            ("all", "bench", BENCH, 1, 477),
            ("replay", "cases", CASES, 2, 104),
            ("focus", "bench", BENCH, 6, 36),
        ):
            def key(row):
                return tuple(row[f] for f in fields)

            original = {key(row): row["checksum"] for row in read(DATA / f"{source}-{v}.csv")
                        if prefix != "focus" or focused(row)}
            path = folder / f"{prefix}-{v}.csv"
            rows = read(path)
            trial = "trial" if source == "bench" else "round"
            observed = Counter((key(row), int(row[trial])) for row in rows)
            expected = Counter((k, i) for k in original for i in range(repeats))
            if len(original) != count or observed != expected:
                raise ValueError(f"{path}: unexpected, duplicate or missing trials")
            hashes = defaultdict(set)
            groups = defaultdict(list)
            for r in rows:
                if r.get("scenario", "").startswith("hash-"):
                    hashes[r["scenario"]].add(r["checksum"])
                elif r["checksum"] != original[key(r)]:
                    raise ValueError(f"{path}: wrong result {r}")
                if source == "bench":
                    n, calls, saved, errors = (int(r[k]) for k in ("n", "evaluations", "saved", "errors"))
                    if (not r["runtime"].startswith(f"{v}.") or not 0 <= calls <= n or calls + saved != n
                            or errors != (n if r["case"] == "failure" else 0)):
                        raise ValueError(f"{path}: bad counters {r}")
                if prefix == "focus":
                    groups[r["case"], r["passes"], r["arm"]].append(r)
                    if r["arm"] in ("Identity", "Value128"):
                        hit = r["case"] == "rate" or r["arm"] == "Value128"
                        if calls != (0 if hit else n):
                            raise ValueError(f"{path}: unexpected reuse {r}")
            if prefix == "replay":
                if len(hashes) != 4 or any(len(values) != 1 for values in hashes.values()):
                    raise ValueError(f"{path}: in-process hash mismatch")
                trace = (folder / f"replay-{v}.txt").read_text(encoding="utf-8")
                if trace != (DATA / f"trace-{v}.txt").read_text(encoding="utf-8"):
                    raise ValueError(f"{path}: incorrect replay trace")
            print(f"net{v} {prefix}: {len(rows)} rows OK")
            if groups:
                print("case passes arm ns/op B/op evaluations (medians)")
            for group, samples in groups.items():
                print(*group, *(round(median(float(r[k]) for r in samples), 4)
                                for k in ("nsPerOp", "bytesPerOp", "evaluations")))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, nargs="?", default=HERE)
    confirm(parser.parse_args().directory)
