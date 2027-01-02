"""Tabulate the fixed D1 questions. Usage: python3 check_calibration.py calibration.tsv"""
from collections import Counter, defaultdict
import csv
import hashlib
from statistics import mean
import sys


def require(ok, message):
    if not ok:
        raise ValueError(message)


def put(digest, *fields):
    digest.update(("\t".join(fields) + "\n").encode())


def summarize(path):
    labels = hashlib.sha256()
    reference = hashlib.sha256()
    counts = defaultdict(Counter)
    with open(path, encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t"):
            g, i, b, t, q, y, z, rule, whole, body, condition, reason, work = row.values()
            context = (g, i, b, t, q)
            put(labels, *context, y, z, rule)
            proved, local = whole == "Proved", body == "Proved"
            partial = whole == "Unknown" and local
            require(whole in ("Proved", "Unknown") and body in ("Proved", "Unknown"), context)
            require(not proved or (y != "F" and local), context)
            require(not local or z != "F", context)
            require((int(work) > int(b)) == (reason == "budget"), context)
            require(reason in ("proved", "budget", "unsupported", "gap", "site", "site+gap"), context)
            require(proved == (reason == "proved") and condition == str(int(reason == "gap")), context)
            require(reason not in ("budget", "unsupported") or not local, context)
            require(reason != "gap" or partial, context)
            if g == "fixed":
                # #692 --storage-demand, projected to the usual traversal.
                old = {"proved": "absent", "budget": "Work limit", "site+gap": "site",
                       "unsupported": "Expected an ordinary managed IL body"}.get(reason, reason)
                put(reference, i, b, t, q, whole, work, old)
            c = counts[g, i, b, q]
            c.update(["n", reason, "truth-" + y])
            c["provedTrue"] += proved and y == "T"
            c["partial"] += partial
            c["partialTrue"] += partial and z == "T"
            # No Refuted without a witness. No credit for assuming the desired result.
            c["useful"] += (proved and y == "T") or (partial and z == "T")
    # Fixed before comparing variants. Reject missing, duplicated, reordered or
    # relabelled observations, including rows where no answer was available.
    require(labels.hexdigest() == "4b5456c99de36515b81e08918ac1d4086e21496536aa0396d129b1b122573a7b",
            "Review the D1 cohort, order or independent labels")
    require(reference.hexdigest() == "db9709bd34d7bbe564bde910d66775a84c122c705367a69a79721ab84d2c2bf7",
            "Review the #692 per-entry control")
    return counts


def report(counts):
    columns = "n truth-T provedTrue truth-F truth-? proved partial partialTrue useful budget unsupported gap site site+gap".split()
    print("group image budget query", *columns, "useful/n%")
    for group in ("control", "fixed", "calibration"):
        images = sorted({i for g, i, _, _ in counts if g == group})
        for budget in ("256", "2000"):
            for query in ("read", "write"):
                cells = [counts[group, i, budget, query] for i in images]
                for image, c in zip(images + ["all"], cells + [sum(cells, Counter())]):
                    print(group, image, budget, query, *(c[k] for k in columns), f"{100*c['useful']/c['n']:.3f}")
                print("equal-image", group, budget, query, "useful/n%",
                      f"{mean(100*c['useful']/c['n'] for c in cells):.3f}")


if __name__ == "__main__":
    report(summarize(sys.argv[1]))
