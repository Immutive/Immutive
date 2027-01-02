"""Score first-field exclusions of absence against both frozen #707 results."""
from collections import Counter, defaultdict
import hashlib
from statistics import mean
import sys

from check_calibration import require
from check_storage_budget import classify, measure
from check_storage_leaves import key, rows


def compare_fields(baseline, entries, leaves, demand, fields):
    previous = measure(baseline, entries, leaves, demand)
    labels = {key(r): r for r in rows(entries)}
    calls = {key(r): r for r in rows(leaves)}
    events = {}
    for r in rows(fields):
        k = key(r)
        require(k not in events and r["eh"] in ("0", "1"), r)
        op, field = r["op"], int(r["field"], 16)
        if op == "?":
            require(r["offset"] == "-1" and field == 0, r)
        else:
            require(op in ("Ldfld", "Stfld", "Ldsfld", "Stsfld") and int(r["offset"]) >= 0, r)
            require(0x04000000 < field <= 0x04ffffff and
                    r["entry"] in ("object", "static", "cell", "derived"), r)
            require(op in ("Ldsfld", "Stsfld") or r["entry"] != "static", r)
        events[k] = r
    require(events.keys() == labels.keys(), "Check the full population, including unknowns")
    with open(fields, "rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() ==
                "ebe7fb3c74889d2e8ab1a02d234aa591a2ba84081619dbad58e6bc00859826b4",
                "Check field and receiver identity, offset, entry and region")

    counts = defaultdict(Counter)
    for mode, path in (("usual", baseline), ("demand", demand)):
        for r in rows(path):
            g, i, b, _, q = list(r.values())[:5]
            if g == "control":
                continue
            e = events[key(r)]
            found = e["op"] in (("Ldfld", "Ldsfld") if q == "read" else ("Stfld", "Stsfld"))
            prior = r["truth"] == "F"
            checked = r["matched"] == "1"
            hit = r["result"] == "Refuted"
            if found:
                require(not any(classify(r, labels, calls)), (r, e))
                require(r["whole"] == r["body"] == "Unknown", (r, e))
                require(not hit or r["offset"] == e["offset"], (r, e))
            c = counts[mode, g, i, b, q]
            c["n"] += 1
            c["prior"] += prior
            c["overlap"] += found and prior
            c["newFalse"] += found and not prior
            c["newEH"] += found and not prior and e["eh"] == "1"
            c["checkedEH"] += found and not prior and hit and e["eh"] == "1"
            c["newChecked"] += found and hit and not checked
            c["false"] += prior or found
            c["verified"] += checked or found and hit
            c["missed"] += (prior or found) and not (checked or found and hit)
            c["unchecked"] += hit and not (found or checked)
            if found and not prior:
                c["scope " + e["entry"]] += 1
                if not hit:
                    reason = r["reason"] if r["search"] == "skipped" else r["search"].split(" at IL_")[0]
                    c["missing " + e["entry"] + " " + reason] += 1
    for (mode, g, i, b, q), c in counts.items():
        p = previous[g, i, b, q]
        require(c["n"] == p["n"] and c["false"] == c["verified"] + c["missed"], c)
        c["after"] = p["after" if mode == "demand" else "before"] + c["newChecked"]
    return counts


def report(counts):
    cols = "n prior overlap newFalse newEH checkedEH newChecked false verified missed unchecked after".split()
    print("mode group image limit property", *cols)
    for mode in ("usual", "demand"):
        for g in ("fixed", "calibration"):
            images = sorted({i for _, group, i, _, _ in counts if group == g})
            for b in ("256", "2000"):
                for q in ("read", "write"):
                    cells = [counts[mode, g, i, b, q] for i in images]
                    total = sum(cells, Counter())
                    for i, c in zip(images + ["all"], cells + [total]):
                        print(mode, g, i, b, q, *(c[k] for k in cols))
                    rated = [c for c in cells if c["false"]]
                    rate = mean(100*c["verified"]/c["false"] for c in rated) if rated else None
                    print("equal-image", mode, g, b, q, "verified/false%", rate, "rated", len(rated),
                          "after/n%", mean(100*c["after"]/c["n"] for c in cells),
                          "newFalse-excluding-largest", total["newFalse"] - max(c["newFalse"] for c in cells),
                          {k: v for k, v in total.items() if k.startswith(("scope ", "missing "))})


if __name__ == "__main__":
    report(compare_fields(*sys.argv[1:]))
