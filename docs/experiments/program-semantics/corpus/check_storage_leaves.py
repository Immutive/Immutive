"""Cross-check the one-transfer reference against the frozen #700 answers and #704 labels."""
from collections import Counter, defaultdict
import csv
import hashlib
import sys

from check_calibration import require
from check_storage_entries import summarize


def rows(path):
    with open(path, encoding="utf-8", newline="") as f:
        yield from csv.DictReader(f, delimiter="\t")


def key(r):
    return r["group"], r["image"], r["token"]


def local_truth(r, entry):
    return r["body-truth"] == "T" or any(
        entry[prefix + "body-" + r["property"]] == "T" for prefix in ("", "more-", "derived-"))


def compare(baseline, labels, leaves):
    # Include the checks on every prior answer, the fixed selection and costs.
    old = summarize(baseline, labels)
    previous = {key(r): r for r in rows(labels)}
    candidates = {}
    for r in rows(leaves):
        k = key(r)
        require(k not in candidates and r["instantiated"] in ("0", "1"), k)
        require(r["read"] in ("T", "?") and r["write"] in ("T", "?"), r)
        require((r["instantiated"] == "1") == bool(r["definitions"]), r)
        if r["definitions"]:
            require(all(0x06000000 < int(t, 16) <= 0x06FFFFFF for t in r["definitions"].split(",")), r)
        candidates[k] = r
    require(candidates.keys() == previous.keys(), "Different entries")
    with open(leaves, "rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() ==
                "71ae96c692b314ec1d2c70e4587487c9ea9e5caa62af14e49286edd5ae8afd73",
                "Review changes to transfers, labels or shared definitions")
    counts = defaultdict(Counter)
    for g, i, b, q in old:
        for mode in ("direct", "instantiated"):
            counts[g, i, b, q, mode] = Counter()
    definitions = defaultdict(Counter)
    outside = Counter()
    for r in rows(baseline):
        if r["group"] == "control":
            continue
        k = key(r)
        g, i, _ = k
        a, p = candidates[k], previous[k]
        q = r["property"]
        if a[q] != "T":
            continue
        require(r["result"] != "Refuted" and r["truth"] != "F" and r["body-truth"] != "F", r)
        if not local_truth(r, p):
            # Keep the #704 cohort even where the new decoder alone could
            # exclude an access. The previous local label also proves input existence.
            if r["limit"] == "2000":
                outside[g, q] += 1
            continue
        require(r["truth"] == "?" and all(p[prefix + q] == "?" for prefix in ("", "more-", "derived-")), r)
        mode = "instantiated" if a["instantiated"] == "1" else "direct"
        c = counts[g, i, r["limit"], q, mode]
        c["newTrue"] += 1
        c[r["reason"]] += 1
        c["alreadyPartial"] += r["whole"] == "Unknown" and r["body"] == "Proved"
        if mode == "instantiated" and r["limit"] == "2000":
            for token in set(a["definitions"].split(",")):
                definitions[g, q][i, token] += 1
    for k, c in sorted(definitions.items()):
        print(*k, "definition count", len(c), "top", c.most_common(3), file=sys.stderr)
    print("outside prior local truths", dict(outside), file=sys.stderr)
    return counts


def report(counts):
    columns = "newTrue proved alreadyPartial gap site site+gap budget unsupported".split()
    print("group image limit property type", *columns)
    for g in ("fixed", "calibration"):
        images = sorted({i for group, i, _, _, _ in counts if group == g})
        for b in ("256", "2000"):
            for q in ("read", "write"):
                for mode in ("direct", "instantiated"):
                    cells = [counts[g, i, b, q, mode] for i in images]
                    for i, c in zip(images + ["all"], cells + [sum(cells, Counter())]):
                        require(c["newTrue"] == sum(c[x] for x in columns[1:] if x != "alreadyPartial"), c)
                        print(g, i, b, q, mode, *(c[x] for x in columns))


if __name__ == "__main__":
    report(compare(*sys.argv[1:]))
