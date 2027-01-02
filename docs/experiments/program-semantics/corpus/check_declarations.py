"""All rows of the fixed singly unresolved group, including failed lookups."""
from collections import Counter, defaultdict
from pathlib import Path
import sys

from check_netstandard import digest, rows


def check(demand, expected, observed):
    assert digest(demand.read_bytes()) == "cd51da1e53f85f9a3ab83ba70bdb6edc9a64a04500a5f1bf3961f1411730111c"
    assert digest(expected.read_bytes()) == "abdf7b29c880849011117949893dd557718d5894f2b1c3e566d24cb05dda69dd"
    old = {(r["image"], r["token"]): r for r in rows(demand) if r["mode"] == "full" and r["limit"] == "2000"}
    labels = {(r["image"], r["token"]): r for r in rows(expected)}
    assert len(labels) == 1052 and len(old) == 6254
    seen, stats, samples = {}, defaultdict(Counter), {}
    budgets = ("2000", "10000000")
    for r in rows(observed):
        n, key = r["limit"], (r["image"], r["token"])
        e, prior = labels[key], old[key]
        assert n in budgets and (n, key) not in seen
        for k in ("caller", "offset", "operand"):
            assert r[k] == e[k]
        cost = sum(int(r[k] or 0) for k in ("root", "lookup", "body", "join"))
        assert (cost > int(n)) == (r["reason"] == "Work limit") and r["root"] == prior["work"]
        assert r["reason"] and (r["reason"] == "complete") == bool(r["remaining"])
        assert n == budgets[0] or cost <= int(n)
        if r["candidate"] or cost <= int(n):
            assert (r["candidate"] or "-") == e["candidate"], (r, e)
        if cost <= int(n):
            assert (e["candidate"] == "-") == (r["reason"] != "complete")
        summary = tuple(r[k] for k in ("read","write","candidate","root","lookup","body","join","remaining","reason"))
        seen[n, key] = summary
        if n != budgets[0] and seen[budgets[0], key][-1] != "Work limit":
            assert seen[budgets[0], key] == summary
        for q in ("read", "write"):
            if prior[q] != "Unknown" or prior["conditional"+q.title()] != "Proved":
                assert r[q] == "-"
                continue
            state = r[q]
            assert state in ("open", "coverage", "contract", "possible", "budget")
            assert (state == "budget") == (cost > int(n))
            assert (state == "open") == (e["candidate"] == "-")
            if state in ("coverage", "contract"):
                assert (state == "coverage") == (int(r["remaining"]) == 0)
            family = "collections" if r["image"].startswith("System.Collections") else "text"
            for scope in (family, "all"):
                stats[n, scope, q, e["origin"]][state] += 1
            samples.setdefault((state, q, e["origin"]), (r["image"], r["token"], r["operand"], r["candidate"], cost))
    assert len(seen) == 2 * len(labels)
    print("entries", len(labels), "matched", sum(e["candidate"] != "-" for e in labels.values()))
    print("unique bodies", len({(r["image"], r["candidate"]) for r in labels.values() if r["candidate"] != "-"}))
    for k in sorted(stats):
        print(*k, dict(stats[k]))
    for k in sorted(samples):
        print("sample", *k, *samples[k])


if __name__ == "__main__":
    check(*map(Path, sys.argv[1:]))
