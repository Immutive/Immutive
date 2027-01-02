"""Compare paired storage queries. Pass stdout TSV and stderr selection log from the same run."""
from collections import Counter, defaultdict
import csv
import hashlib
from statistics import mean
import sys

from check_calibration import put, require


def summarize(path, log):
    before = hashlib.sha256()
    counts = defaultdict(Counter)
    rows = {}
    with open(path, encoding="utf-8", newline="") as stream:
        reader = csv.reader(stream, delimiter="\t")
        put(before, *next(reader)[:13])
        for row in reader:
            g, i, b, t, q, y, z, rule, whole, body, condition, reason, work, result, offset, match, extra, search = row
            put(before, *row[:13])
            k = g, i, t
            key = b, q
            r = rows.setdefault(k, {})
            require(key not in r, (k, key))
            r[key] = (y, z, rule, work, extra, search, int(offset))
            refuted = result == "Refuted"
            checked = match == "1"
            require(y in ("T", "F", "?") and z in ("T", "F", "?") and match in ("0", "1"), row)
            require(reason in ("proved", "budget", "unsupported", "gap", "site", "site+gap"), row)
            require((whole == "Proved") == (reason == "proved") and condition == str(int(reason == "gap")), row)
            require(reason != "gap" or body == "Proved", row)
            require(reason not in ("budget", "unsupported") or (search == "skipped" and whole == body == "Unknown"), row)
            require(whole in ("Proved", "Unknown") and body in ("Proved", "Unknown"), row)
            require(whole != "Proved" or (y != "F" and body == "Proved"), row)
            require(body != "Proved" or z != "F", row)
            require(int(work) >= 0 and int(extra) >= 0 and bool(search), row)
            require((int(work) > int(b)) == (reason == "budget"), row)
            require((int(extra) == 0) == (search == "skipped"), row)
            require((int(work) + int(extra) > int(b)) == (reason == "budget" or search == "Work limit"), row)
            require(int(offset) >= 0 if refuted else offset == "-1", row)
            require(not checked or (refuted and y == "F"), row)
            if refuted:
                require(search == "found" and int(work) + int(extra) <= int(b), row)
                require(whole == body == "Unknown" and y != "T" and z != "T", row)
            else:
                require(whole == result, row)
            c = counts[g, i, b, q]
            c.update(["n", "truth-" + y, reason])
            proved = whole == "Proved" and y == "T"
            partial = whole == "Unknown" and body == "Proved" and z == "T"
            c["provedTrue"] += proved
            c["partialTrue"] += partial
            c["before"] += proved or partial
            c["checked"] += checked
            c["unchecked"] += refuted and not checked
            c["after"] += proved or checked or partial
            if y == "F" and not checked:
                c["missing " + (reason if search == "skipped" else search.split(" at IL_")[0])] += 1
            # One search per entry, shared by both queries.
            c["attempts"] += int(extra) > 0
            c["exhausted"] += search == "Work limit"
            c["baseWork"] += int(work)
            c["extraWork"] += int(extra)

    # Check also for a lost entry with all four rows missing.
    selected = {}
    with open(log, encoding="utf-8") as stream:
        for fields in csv.reader(stream, delimiter="\t"):
            if fields and fields[0] in ("control", "fixed", "calibration", "validation"):
                g, i, n = fields
                require((g, i) not in selected and int(n) > 0, fields)
                selected[g, i] = int(n)
    require(Counter((g, i) for g, i, _ in rows) == selected, "Entry count mismatch")
    for k, r in rows.items():
        require(set(r) == {(b, q) for b in ("256", "2000") for q in ("read", "write")}, k)
        for b in ("256", "2000"):
            x, y = r[b, "read"], r[b, "write"]
            require(x[3:6] == y[3:6] and (x[-1] >= 0) + (y[-1] >= 0) == (x[5] == "found"), k)
        for q in ("read", "write"):
            require(r["256", q][:3] == r["2000", q][:3], k)
    if {g for g, _, _ in rows} == {"validation"}:
        require({i for _, i, _ in rows} == {"Microsoft.Extensions.FileSystemGlobbing", "Microsoft.Extensions.Logging",
                                          "Microsoft.NET.StringTools", "NuGet.Versioning"}, "Validation selection")
        print("validation baseline", before.hexdigest())
    else:
        require(before.hexdigest() == "8bc6d8e3daa30f217a879fe566c57bdd15d4975d5e0084cfff692311b172cb48",
                "D1 selection, labels, results or work changed")
    return counts


def report(counts):
    columns = "n truth-T provedTrue truth-F checked unchecked partialTrue before after attempts exhausted baseWork extraWork".split()
    print("group image budget query", *columns, "useful/n%")
    for g in sorted({g for g, _, _, _ in counts}):
        images = sorted({i for group, i, _, _ in counts if g == group})
        for b in ("256", "2000"):
            for q in ("read", "write"):
                cells = [counts[g, i, b, q] for i in images]
                total = sum(cells, Counter())
                for image, c in zip(images + ["all"], cells + [total]):
                    print(g, image, b, q, *(c[k] for k in columns), f"{100*c['after']/c['n']:.3f}")
                rated = [c for c in cells if c["truth-F"]]
                rate = mean(100*c["checked"]/c["truth-F"] for c in rated) if rated else None
                print("equal-image", g, b, q, "useful/n%", mean(100*c["after"]/c["n"] for c in cells),
                      "checked/F%", rate, "rated", len(rated), {k: v for k, v in total.items() if k.startswith("missing ")})


if __name__ == "__main__":
    report(summarize(sys.argv[1], sys.argv[2]))
