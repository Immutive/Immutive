"""Compare both work allocations against the same independent absence labels."""
from collections import Counter, defaultdict
import hashlib
from statistics import mean
import sys

from check_calibration import require
from check_storage_leaves import compare, key, local_truth, rows


def score(r, whole, local):
    proved = r["whole"] == "Proved"
    hit = r["result"] == "Refuted"
    require(r["whole"] in ("Proved", "Unknown") and r["body"] in ("Proved", "Unknown"), r)
    require(not proved or (r["body"] == "Proved" and r["truth"] != "F"), r)
    require(r["body"] != "Proved" or r["body-truth"] != "F", r)
    require((r["reason"] == "gap") == (r["condition"] == "1"), r)
    require((int(r["work"]) > int(r["limit"])) == (r["reason"] == "budget"), r)
    over = int(r["work"]) + int(r["extra"]) > int(r["limit"])
    require(over == (r["reason"] == "budget" or r["search"] == "Work limit"), r)
    if hit:
        require(not (whole or local or proved or over) and r["body"] == "Unknown" and
                int(r["offset"]) >= 0 and r["search"] == "found", r)
        if r["matched"] == "1":
            require(r["truth"] == "F", r)
            return "refuted"
        return "unchecked"
    require(r["result"] == r["whole"] and r["matched"] == "0" and r["offset"] == "-1", r)
    if proved and whole:
        return "proved"
    return "partial" if not proved and r["body"] == "Proved" and local else "other"


def classify(a, labels, calls):
    """Return independently checked absence (whole and direct) for this entry."""
    whole, local = a["truth"] == "T", a["body-truth"] == "T"
    if a["group"] != "control":
        p, q = labels[key(a)], a["property"]
        local = local_truth(a, p)
        whole |= any(p[z + q] == "T" for z in ("", "more-", "derived-"))
        whole |= local and calls[key(a)][q] == "T"
    return whole, local


def measure(baseline, entries, leaves, demand):
    # Check all previous digests, entry selection and exclusion rules first.
    compare(baseline, entries, leaves)
    labels = {key(r): r for r in rows(entries)}
    calls = {key(r): r for r in rows(leaves)}
    counts = defaultdict(Counter)
    for a, b in zip(rows(baseline), rows(demand), strict=True):
        g, i, limit, _, q = list(a.values())[:5]
        require(list(a.values())[:8] == list(b.values())[:8] and a["whole"] == b["whole"], (a, b))
        cuts = int(b["cuts"])
        require((cuts == -1) if b["reason"] in ("budget", "unsupported") else (cuts >= 0), b)
        if a["reason"] not in ("budget", "unsupported"):
            require(cuts >= 0 and int(b["work"]) + cuts <= int(a["work"]) and a["body"] == b["body"], (a, b))
        if a["result"] != "Unknown":
            require(all(a[k] == b[k] for k in ("result", "offset", "matched")), (a, b))

        whole, local = classify(a, labels, calls)
        old, new = score(a, whole, local), score(b, whole, local)
        if old != new:
            require(old == "other" and cuts > 0 and new in ("partial", "refuted", "unchecked"), (a, b))
        c = counts[g, i, limit, q]
        c["n"] += 1
        c[new] += 1
        c["before"] += old in ("proved", "refuted", "partial")
        c["after"] += new in ("proved", "refuted", "partial")
        c["gainBody"] += old != new and new == "partial"
        c["gainRef"] += old != new and new == "refuted"
        c["cutGap"] += cuts > 0 and b["condition"] == "1"
        c["budget"] += b["reason"] == "budget"
        # Charge the two properties and their shared search once per entry.
        if q == "read":
            for k, r in (("baseWork", a), ("work", b)):
                c[k] += min(int(limit), int(r["work"]) + int(r["extra"]))
    with open(demand, "rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() ==
                "c42debd4cf968e8212cf2b713eb8071faeaaafe0ed0b52df11b74ae215b7dc0d",
                "Review changes to answers, work, cuts or witness locations")
    return counts


def report(counts):
    cols = "n before after proved refuted partial unchecked gainBody gainRef cutGap budget baseWork work".split()
    print("group image limit property", *cols)
    for g in ("fixed", "calibration", "control"):
        images = sorted({i for group, i, _, _ in counts if group == g})
        for b in ("256", "2000"):
            for q in ("read", "write"):
                cells = [counts[g, i, b, q] for i in images]
                total = sum(cells, Counter())
                for i, c in zip(images + ["all"], cells + [total]):
                    print(g, i, b, q, *(c[k] for k in cols))
                print("equal-image", g, b, q, "after/n%", mean(100*c["after"]/c["n"] for c in cells),
                      "gainBody-excluding-largest", total["gainBody"] - max(c["gainBody"] for c in cells))


if __name__ == "__main__":
    report(measure(*sys.argv[1:]))
