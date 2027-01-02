"""Reproduce D2 on the fixed 16 images. Input is the output directory of the five runs."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
from statistics import mean
import sys

from check_calibration import require
from check_storage_budget import classify, score
from check_storage_leaves import key, rows


# Raw results of the first run, including both sets of controls.
digests = {
    "entries": "fe94ede4295dabd874cec31deffdf984491590aa97d88f073c7bc838ebea901e",
    "fields": "e1cf3a511943c7b496a971bed14bb54a847e0f86ead8df10102e8f65c4f99dc3",
    "leaves": "b9eed3488ee4a4a358feff4e296669c99bf73579dce2141a9e16b8d8a672c23c",
    "witness": "98304802d769b19ee7bf5174c3423d20f5b3b511be84922d419ddea233b0f9ac",
    "demand": "0e88362e59c624da50d87d7e91fa38dfa79ae9a299b160cabb9fb2749a6a0c42",
}


def collect(root, *, expected=digests, groups=("validation",), images=16, entries_count=4517):
    paths = {name: root / (name + ".tsv") for name in expected}
    for name, path in paths.items():
        require(hashlib.sha256(path.read_bytes()).hexdigest() == expected[name], name)
    with (root / "fields.err").open() as log:
        selection = {x[1]: int(x[2]) for x in map(str.split, log) if x[0] == "selected"}
    require(len(selection) == images and sum(selection.values()) == entries_count, selection)
    print("zero entries", [i for i, n in selection.items() if n == 0])
    entries, calls, events = ({key(r): r for r in rows(paths[k])} for k in ("entries", "leaves", "fields"))
    require(entries.keys() == events.keys() == calls.keys() and
            Counter(i for g, i, t in entries) == Counter(selection), "Check denominators")
    counts = defaultdict(Counter)
    for a, b in zip(rows(paths["witness"]), rows(paths["demand"]), strict=True):
        require(list(a.values())[:8] == list(b.values())[:8] and a["whole"] == b["whole"], (a, b))
        g, i, limit, _, q = list(a.values())[:5]
        if g == "control":
            continue
        require(g in groups, g)
        if a["reason"] not in ("budget", "unsupported"):
            require(int(b["cuts"]) >= 0 and int(b["work"]) + int(b["cuts"]) <= int(a["work"]) and
                    a["body"] == b["body"], (a, b))
        if a["result"] != "Unknown":
            require(all(a[x] == b[x] for x in ("result", "offset", "matched")), (a, b))

        whole, local = classify(a, entries, calls)
        event = events[key(a)]
        field = event["op"] in (("Ldfld", "Ldsfld") if q == "read" else ("Stfld", "Stsfld"))
        prior = a["truth"] == "F"
        require(not (field or prior) or not (whole or local or calls[key(a)][q] == "T"), a)
        for mode, r in (("usual", a), ("demand", b)):
            verdict = score(r, whole, local)
            hit = r["result"] == "Refuted"
            if field:
                require(r["body"] == "Unknown" and (not hit or r["offset"] == event["offset"]), (r, event))
            checked = verdict == "refuted" or field and hit
            useful = (verdict == "proved") + checked + (verdict == "partial")
            require(useful <= 1, r)
            c = counts[mode, i, limit, q]
            c["n"] += 1
            c["true"] += whole
            c["proved"] += verdict == "proved"
            c["oldF"] += prior
            c["oldR"] += verdict == "refuted"
            c["false"] += prior or field
            c["verified"] += checked
            c["partial"] += verdict == "partial"
            c["useful"] += useful
            c["unmatched"] += hit and not checked
            c["rawP"] += r["result"] == "Proved"
            c["rawU"] += r["result"] == "Unknown"
            c["budget"] += r["reason"] == "budget"
            if (prior or field) and not checked:
                reason = r["reason"] if r["search"] == "skipped" else r["search"].split(" at IL_")[0]
                c["missing " + reason] += 1
    return counts


def report(counts, entries_count=4517):
    cols = "n true proved oldF oldR false verified partial useful unmatched rawP rawU budget".split()
    print("mode image limit question", *cols)
    for mode in ("usual", "demand"):
        for limit in ("256", "2000"):
            for question in ("read", "write", "both"):
                images = defaultdict(Counter)
                for (m, i, b, q), c in counts.items():
                    if m == mode and b == limit and question in (q, "both"):
                        images[i].update(c)
                total = sum(images.values(), Counter())
                require(total["n"] == entries_count * (2 if question == "both" else 1), total)
                for i, c in [*sorted(images.items()), ("all", total)]:
                    print(mode, i, limit, question, *(c[k] for k in cols))
                rated = [c for c in images.values() if c["false"]]
                largest = max(images, key=lambda i: images[i]["false"])
                rest = total - images[largest]
                print("equal-image", mode, limit, question, mean(100*c["useful"]/c["n"] for c in images.values()),
                      "verified/false%", mean(100*c["verified"]/c["false"] for c in rated) if rated else None,
                      "rated", len(rated), "exclude", largest, rest["verified"], rest["false"],
                      {k: v for k, v in total.items() if k.startswith("missing ")})


if __name__ == "__main__":
    report(collect(Path(sys.argv[1])))
