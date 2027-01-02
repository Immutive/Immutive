"""Check paired refinements on the frozen #708 population and the 16-image replication."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
from statistics import mean
import sys

from check_calibration import require
from check_storage_budget import classify, score
from check_storage_leaves import key, rows

# The previous five files are inputs, including failed searches. Regenerate
# these with their original driver. Do not derive truth from the new answers.
frozen = {
    "known": (
        "0e5c7e8b522ab325ba529b0a6463b4b91ca8b4b7aa800b2110fa6435130362dd",
        "71ae96c692b314ec1d2c70e4587487c9ea9e5caa62af14e49286edd5ae8afd73",
        "ebe7fb3c74889d2e8ab1a02d234aa591a2ba84081619dbad58e6bc00859826b4",
        "aef20440e674a219342ec3886297cf102dcb3907838fc75e6b75052b2e65861c",
        "c42debd4cf968e8212cf2b713eb8071faeaaafe0ed0b52df11b74ae215b7dc0d",
    ),
    "extra": (
        "fe94ede4295dabd874cec31deffdf984491590aa97d88f073c7bc838ebea901e",
        "b9eed3488ee4a4a358feff4e296669c99bf73579dce2141a9e16b8d8a672c23c",
        "e1cf3a511943c7b496a971bed14bb54a847e0f86ead8df10102e8f65c4f99dc3",
        "98304802d769b19ee7bf5174c3423d20f5b3b511be84922d419ddea233b0f9ac",
        "0e88362e59c624da50d87d7e91fa38dfa79ae9a299b160cabb9fb2749a6a0c42",
    ),
}


def pairs(path):
    it = rows(path)
    for read in it:
        write = next(it)
        require((read["property"], write["property"]) == ("read", "write"), (read, write))
        require(all(read[k] == write[k] for k in
                    ("group", "image", "token", "limit", "search", "extra", "work")), (read, write))
        require((read["result"] == "Refuted") + (write["result"] == "Refuted") ==
                (read["search"] == "found"), (read, write))
        yield read, write


def retain(old, new):
    # Inputs, prior truth, summary verdicts, assumptions, work and cuts.
    require(old.keys() == new.keys() and list(old.values())[:13] == list(new.values())[:13] and
            old.get("cuts") == new.get("cuts"), (old, new))
    if old["search"] in ("found", "skipped") or old["group"] == "control":
        require(old == new, (old, new))
    if old["result"] != "Unknown":
        require(old["result"] == new["result"], (old, new))
    require(int(new["extra"]) >= 0 and new["search"], new)


def transitions(baseline, current, previous):
    if previous is None:
        yield from zip(pairs(baseline), pairs(current), strict=True)
        return
    # Compare adjacent versions without discarding the original inputs or
    # allowing a change to the original summary to pass through the middle.
    for frozen_pair, older, newer in zip(pairs(baseline), pairs(previous), pairs(current), strict=True):
        for reference, old in zip(frozen_pair, older, strict=True):
            retain(reference, old)
        yield older, newer


def compare(group, base, candidate, previous=None):
    names = ("entries", "leaves", "fields", "witness", "demand")
    paths = [base / (s + ".tsv") for s in names]
    for path, digest in zip(paths, frozen[group], strict=True):
        with path.open("rb") as f:
            require(hashlib.file_digest(f, "sha256").hexdigest() == digest, path)
    labels, calls, fields = ({key(r): r for r in rows(p)} for p in paths[:3])
    require(labels.keys() == calls.keys() == fields.keys(), "Different cohorts")
    counts = defaultdict(Counter)
    usual_pairs, demand_pairs = (transitions(p, candidate / p.name, previous / p.name if previous else None)
                                  for p in paths[3:])
    for (a, x), (b, y) in zip(usual_pairs, demand_pairs, strict=True):
        for prev, light, usual, demand in zip(a, b, x, y, strict=True):
            retain(prev, usual)
            retain(light, demand)
            if usual["result"] != "Unknown":
                require(all(usual[k] == demand[k] for k in ("result", "matched", "offset")), (usual, demand))
            k = key(prev)
            g, image, _ = k
            if g == "control":
                continue
            prop, limit = prev["property"], int(prev["limit"])
            whole, local = classify(prev, labels, calls)
            e = fields[k]
            field = e["op"] in (("Ldfld", "Ldsfld") if prop == "read" else ("Stfld", "Stsfld"))
            for mode, old, new in (("usual", prev, usual), ("demand", light, demand)):
                if previous:
                    score(old, whole, local)
                verdict = score(new, whole, local)
                hit = new["result"] == "Refuted"
                if field and hit:
                    require(e["offset"] == new["offset"], (new, e))
                checked = verdict == "refuted" or hit and field
                old_hit = old["result"] == "Refuted"
                require(not hit or old_hit or old["result"] == "Unknown", new)
                require(old["matched"] == new["matched"], (old, new))
                c = counts[g, mode, limit, prop, image]
                c["n"] += 1
                c["false"] += field or old["truth"] == "F"
                c["verified"] += checked
                c["gain"] += checked and not old_hit
                c["outside"] += hit and not checked
                c["newOutside"] += hit and not checked and not old_hit
                c["proved"] += verdict == "proved"
                c["partial"] += verdict == "partial"
                c["useful"] += checked or verdict in ("proved", "partial")
                c["unknown"] += new["result"] == "Unknown"
                if prop == "read":  # one shared search for the pair
                    for name, r in (("before", old), ("after", new)):
                        c[name] += min(limit, int(r["work"]) + int(r["extra"]))
                        c[name + "Limit"] += r["search"] == "Work limit"
    return counts


def report(counts):
    cols = ("n false verified gain outside newOutside proved partial useful unknown "
            "before after beforeLimit afterLimit").split()
    print("group mode limit property image", *cols)
    for g, mode, b, q in sorted({k[:4] for k in counts}):
        cells = {k[4]: c for k, c in counts.items() if k[:4] == (g, mode, b, q)}
        total = sum(cells.values(), Counter())
        for image, c in [*sorted(cells.items()), ("all", total)]:
            print(g, mode, b, q, image, *(c[k] for k in cols))
        rated = [c for c in cells.values() if c["false"]]
        print("equal-image", g, mode, b, q, "verified/false%",
              mean(100*c["verified"]/c["false"] for c in rated) if rated else None, "rated", len(rated),
              "gains excluding largest", total["gain"] - max(c["gain"] for c in cells.values()))


if __name__ == "__main__":
    require(len(sys.argv) in (4, 5), "Expected group, frozen data, candidate and optional previous output")
    _, group, base, candidate, *previous = sys.argv
    report(compare(group, Path(base), Path(candidate), Path(previous[0]) if previous else None))
