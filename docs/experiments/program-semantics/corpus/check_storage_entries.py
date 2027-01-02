"""Match extra labels to the frozen --storage-witness output. No change to analyzer answers."""
from collections import Counter, defaultdict
import csv
import hashlib
from statistics import mean
import sys

from check_calibration import put, require


def summarize(baseline, labels):
    with open(baseline, "rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() ==
                "aef20440e674a219342ec3886297cf102dcb3907838fc75e6b75052b2e65861c",
                "Check the input images, selection, original labels and every analyzer answer against #700")
    original_labels = hashlib.sha256()
    entries = {}
    addresses = {"Ldarga_s", "Ldloca_s", "Ldarga", "Ldloca"}
    with open(labels, encoding="utf-8", newline="") as f:
        reader = csv.DictReader(f, delimiter="\t")
        put(original_labels, *reader.fieldnames[:9])
        for r in reader:
            g, i, t, rule, read, write, body_read, body_write, unsupported, *extra = r.values()
            put(original_labels, *list(r.values())[:9])
            key = g, i, t
            require(key not in entries, key)
            usable = rule in ("entry-static", "entry-cell", "entry-object")
            require(usable or rule in ("retained", "abstract", "base", "owner", "signature", "constraint"), r)
            require(not unsupported or (usable and read == write == body_read == body_write == "?"), r)
            if unsupported not in addresses:
                require(extra == ["?", "?", "?", "?", ""], r)
            elif r["next"]:
                require(r["next"] not in addresses and extra[:4] == ["?"] * 4, r)
            for whole, local in ((read, body_read), (write, body_write), (extra[0], extra[2]), (extra[1], extra[3])):
                require(whole in ("?", "T") and local in ("?", "T"), r)
                require((local == "?" and whole == "?") or (usable and local == "T"), r)
            entries[key] = r
    require(original_labels.hexdigest() == "f5ebcb397c383b2212719573238d0db6407b8feae7f29ae172663da25e277772",
            "Review changes to entry labels, order or rejection reasons")
    counts = defaultdict(Counter)
    seen = set()
    with open(baseline, encoding="utf-8", newline="") as f:
        for r in csv.DictReader(f, delimiter="\t"):
            g, i, b, t, q, y, z, old, whole, body, _, reason, _, result, _, matched, _, _ = r.values()
            if g == "control":
                continue
            key = g, i, t
            require(key in entries, key)
            seen.add(key)
            label = entries[key]
            rule = label["entry"]
            require((old == "input-unknown") == (rule != "retained"), key)
            require(rule == "retained" or y == z == "?", key)
            full, local = label[q] == "T", label["body-" + q] == "T"
            more, scope = label["more-" + q] == "T", label["more-body-" + q] == "T"
            require(not (local or scope) or result != "Refuted", r)
            proved = whole == "Proved"
            partial = whole == "Unknown" and body == "Proved"
            original = (proved and y == "T") or (partial and z == "T") or matched == "1"
            c = counts[g, i, b, q]
            c["n"] += 1
            c["original"] += original
            c["extraT"] += full
            c["proved"] += full and proved
            c["extraBodyT"] += local
            c["partial"] += local and partial
            c["addressT"] += more
            c["addressProved"] += more and proved
            c["addressPartial"] += scope and partial
            c["total"] += original or ((full or more) and proved) or ((local or scope) and partial)
            c["remainingProof"] += proved and not (full or more) and y != "T"
            if partial and not (local or scope) and z != "T":
                c["remainingPartial"] += 1
                if rule.startswith("entry-"):
                    stop = label["next"] if label["unsupported"] in addresses else label["unsupported"]
                    require(stop, (key, "Local absence contradicts decoded access"))
                    cause = "unsupported-" + stop
                else:
                    cause = rule if rule != "retained" else "old-other"
                c["missing " + cause] += 1
            if (full or more) and not proved:
                c["true " + reason] += 1
    require(seen == entries.keys(), "Unexpected coverage of candidate entries")
    with open(labels, "rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() ==
                "8ed49335f5699226d8db0f51aa03276ca2ba44890b527e619573563d35b868dc",
                "Review the address extension separately from the original entry evidence")
    return counts


def report(counts):
    fields = ("n original extraT proved extraBodyT partial addressT addressProved addressPartial "
              "total remainingProof remainingPartial").split()
    print("group image limit property", *fields, "total/n%")
    for g in ("fixed", "calibration"):
        images = sorted({i for group, i, _, _ in counts if g == group})
        for b in ("256", "2000"):
            for q in ("read", "write"):
                cells = [counts[g, i, b, q] for i in images]
                total = sum(cells, Counter())
                for i, c in zip(images + ["all"], cells + [total]):
                    require(c["total"] == c["original"] + c["proved"] + c["partial"] +
                            c["addressProved"] + c["addressPartial"], (g, i, b, q))
                    print(g, i, b, q, *(c[k] for k in fields), f"{100*c['total']/c['n']:.3f}")
                print("equal-image", g, b, q, "total/n%", mean(100*c["total"]/c["n"] for c in cells),
                      {k: v for k, v in total.items() if k.startswith(("missing ", "true "))})


if __name__ == "__main__":
    report(summarize(sys.argv[1], sys.argv[2]))
