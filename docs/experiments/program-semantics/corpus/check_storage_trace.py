"""Match same-entry witnesses, separating the fixed positive set from discoveries."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
import sys

from check_calibration import require
from check_storage_leaves import key, rows


def read_expected(path):
    pin = "23cb18580b01da54a76f535e1479974e38790454ef0aa96c8f45f4ac735c6f11"
    require(hashlib.sha256(Path(path).read_bytes()).hexdigest() == pin, path)
    return {key(r): r for r in rows(path)}


def check_hit(r, expected, c):
    k = key(r)
    points = [part.split(":") for part in r["path"].split(",")]
    require(points[0] == [k[2], "0"] and r["property"] in ("read", "write"), r)
    nested = [i for i, (m, _) in enumerate(points) if m != k[2]]
    require(r["prior"] == ("0" if nested else "1"), r)
    if not nested:
        require(k not in expected, r)
        c["local"] += 1
        return
    c["after" if points[-1][0] == k[2] else "inside"] += 1
    c["new-" + r["property"]] += 1
    if k not in expected:
        c["unlabelled"] += 1
        return
    e = expected[k]
    i = nested[0]
    require(points[i-1] == [k[2], e["call"]] and points[i] == [e["target"], "0"], r)
    require(points[-1] == [e["target"], e["offset"]] and r["field"] == e["field"] and
            r["property"] == e["property"] and all(t == e["target"] for t, _ in points[i:]), (e, r))
    c["matched"] += 1
    c["no-partial"] += int(e["no-partial"])


def measure(trace, labels, flow):
    expected = read_expected(labels)
    require(len(expected) == 1390, labels)
    with open(flow, "rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() ==
                "1e469085125aa37b5940cbfa05d43155a4d83845e1ef55fba8c5176ce474034b", flow)
    counts = defaultdict(Counter)
    misses = defaultdict(Counter)
    reference = (r for r in rows(flow) if r["limit"] in ("256", "2000"))
    for r, old in zip(rows(trace), reference, strict=True):
        k = key(r)
        n = int(r["limit"])
        require(k == key(old) and r["limit"] == old["limit"] and r["work"] == old["work"], r)
        c = counts[n, k[0]]
        c["entries"] += 1
        reason = r["reason"]
        work = int(r["work"]) + int(r["extra"])
        require((reason == "Work limit") == (work > n), r)
        if k in expected:
            c["expected"] += 1
            c["max-work"] = max(work, c["max-work"])
        if reason == "found":
            check_hit(r, expected, c)
        else:
            require(r["path"] == r["property"] == "-" and not r["field"] and r["prior"] == "0", r)
            if k in expected:
                require(n == 256 and reason == "Work limit", r)
                c["missed"] += 1
            if reason == "Work limit":
                c["budget"] += 1
            if reason.startswith("Unresolved prefix at IL_"):
                reason = "IL " + reason.split(": ")[1]
            misses[n, k[0]][reason] += 1
    for group, c in sorted(counts.items()):
        require(c["expected"] == c["matched"] + c["missed"], group)
        require(c["inside"] + c["after"] == c["matched"] + c["unlabelled"], group)
        print(*group, dict(c))
        print("stops", *group, misses[group].most_common(6))


if __name__ == "__main__":
    measure(*sys.argv[1:])
