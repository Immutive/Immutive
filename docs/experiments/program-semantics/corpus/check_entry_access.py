"""Full outer check on frozen populations, including unknowns and timeouts."""
from collections import Counter, defaultdict
from pathlib import Path
import sys

from check_netstandard import digest, rows
from check_storage_runtime import reference


def measure(root, expected, observed, mode):
    population, _ = reference(root)
    assert digest(expected.read_bytes()) == "63a1f9b5c18dd6fcc8e59ae90faa0262b6edf063c558f5afc7ff100a9c114009"
    labels = {(e["image"], e["token"]): e for e in rows(expected)}
    assert len(labels) == 1307
    terms = dict(static="ValidEntry", this="ValidThis", nonnull="NonNullArray", nonempty="NonEmptyVector")
    stats = defaultdict(Counter)
    assert mode in (Path("direct"), Path("summary"))
    limits = ("8", "256", "2000") if mode == Path("direct") else ("256", "2000", "10000000")
    order = ((i, t, n) for i in population for n in limits for t in population[i])
    hits = {}
    for r, (i, t, n) in zip(rows(observed), order, strict=True):
        assert (r["image"], r["token"], r["limit"]) == (i, t, n)
        k = i, t
        e = labels.get(k)
        c = stats[n, "text" if i.startswith("System.Text.") else "collections"]
        c["entries"] += 1
        cost = int(r["work"]) + int(r["extra"])
        assert (int(r["work"]) == 0) == (mode == Path("direct"))
        assert (r["reason"] == "Work limit") == (cost > int(n)), r
        if r["reason"] != "conditional":
            assert r["reason"] and k not in hits and r["property"] == "-"
            assert not any(r[col] for col in ("guard", "operand", "parameter", "offset"))
            if r["reason"] == "Work limit":
                c["budget"] += 1
            if e:
                assert n != limits[-1] and r["reason"] == "Work limit", (r, e)
                c["missed"] += 1
                c["missed-unknown"] += e["previous"] == "Unknown"
            continue
        assert e and hits.setdefault(k, cost) == cost, r
        assert (r["guard"], r["property"], r["offset"]) == (terms[e["guard"]], e["property"], e["offset"]), (r, e)
        assert (r["operand"] or "-") == e["operand"] and (r["parameter"] or "-") == e["parameter"], (r, e)
        c[e["property"]] += 1
        c[r["guard"]] += 1
        c["previous-" + e["previous"]] += 1
        c["max-extra"] = max(c["max-extra"], int(r["extra"]))
    assert labels.keys() == hits.keys()
    for k, c in stats.items():
        print(*k, dict(c))


if __name__ == "__main__":
    measure(*map(Path, sys.argv[1:]))
