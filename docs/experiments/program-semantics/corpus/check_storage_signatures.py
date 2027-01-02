"""Upper bounds on gains from changing one direct-entry restriction at a time."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
import sys

from check_calibration import require
from check_storage_leaves import key, rows


# Same files as the field and holdout comparisons. Keep unanswered rows.
datasets = {
    "known": (
        "a01f392b977b8a9e5e27b6ceaec4e5f3d7b32a962f0d29cc5c7510f12ed9585c",
        "c42debd4cf968e8212cf2b713eb8071faeaaafe0ed0b52df11b74ae215b7dc0d",
        "ebe7fb3c74889d2e8ab1a02d234aa591a2ba84081619dbad58e6bc00859826b4",
    ),
    "extra": (
        "e8225d599ca41e2a607048f2acb3015ae5b0a250ed8f6bbcd5063307fcc47451",
        "0e88362e59c624da50d87d7e91fa38dfa79ae9a299b160cabb9fb2749a6a0c42",
        "e1cf3a511943c7b496a971bed14bb54a847e0f86ead8df10102e8f65c4f99dc3",
    ),
}


def barriers(signatures, witnesses, fields):
    sig = {key(r): r for r in rows(signatures)}
    hits = {key(r): r for r in rows(fields)}
    require(sig.keys() == hits.keys(), "Different cohorts")
    counts = defaultdict(Counter)
    seen = set()
    for r in rows(witnesses):
        g, i, t = k = key(r)
        if g == "control" or r["limit"] != "2000":
            continue
        q = r["property"]
        require((k, q) not in seen, (k, q))
        seen.add((k, q))
        h = hits[k]
        field = h["op"] in (("Ldfld", "Ldsfld") if q == "read" else ("Stfld", "Stsfld"))
        if not field and r["truth"] != "F":
            continue
        a = sig[k]
        owner = a["owner"] == "True"
        header, result, args = [a[x] == "True" for x in ("header", "result", "arguments")]
        signature = header and result and args
        c = counts[g, i, q]
        c["false"] += 1
        if r["matched"] == "1" or field and r["result"] == "Refuted":
            require(owner and signature and (not field or h["offset"] == r["offset"]), (h, r, a))
            c["verified"] += 1
            continue
        require(r["result"] == "Unknown", r)
        if r["reason"] == "budget":
            c["budget"] += 1
            continue
        if not owner:
            require(r["search"] == "Expected a concrete direct entry on an ordinary class", (r, a))
        else:
            require(not signature and r["search"] in
                    ("Unsupported entry calling convention", "Unsupported direct-entry type"), (r, a))
        group = "signature" if owner else "entry" if signature else "both"
        c[group] += 1
        c[group + "-" + h["entry"]] += 1
        if a["generic"] == "True":
            c[group + "-generic"] += 1
        if not signature:
            c[group + ("-resultOnly" if header and args else "-argumentsOnly" if header and result else "-complex")] += 1
    require(len(seen) == len(sig)*2, "Missing paired results")
    return counts


def report(counts):
    columns = "false verified budget entry signature both".split()
    print("group image property", *columns)
    for g in sorted({k[0] for k in counts}):
        for q in ("read", "write"):
            cells = {i: c for (group, i, prop), c in counts.items() if g == group and q == prop}
            total = sum(cells.values(), Counter())
            for i, c in [*sorted(cells.items()), ("all", total)]:
                require(c["false"] == sum(c[k] for k in columns[1:]), c)
                print(g, i, q, *(c[k] for k in columns))
            print("detail", g, q, {k: n for k, n in total.items() if k not in columns})
            print("additional for 70%", max(0, (total["false"]*7 + 9)//10 - total["verified"]))


if __name__ == "__main__":
    require(len(sys.argv) == 3, "Expected the known and extra cohort directories")
    for directory, expected in zip(sys.argv[1:], datasets.values(), strict=True):
        base = Path(directory)
        inputs = [base / (file + ".tsv") for file in ("signatures", "demand", "fields")]
        for path, digest in zip(inputs, expected, strict=True):
            require(hashlib.sha256(path.read_bytes()).hexdigest() == digest, path)
        report(barriers(*inputs))
