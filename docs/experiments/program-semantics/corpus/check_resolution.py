"""Check selection, budgets and correspondence between the two runs."""
from collections import Counter, defaultdict
from pathlib import Path
import sys

from check_netstandard import digest, rows


def check(previous, now):
    assert digest(previous.read_bytes()) == "f79458f81f6f11180ef935747de16b0709e0dc69b7f4599937202c9e7a0254f7"
    selected = {(r["image"], r["token"], q.title()): sum(int(r[k]) for k in ("root", "lookup", "body", "join"))
                for r in rows(previous) for q in ("read", "write") if r["limit"] == "2000" and r[q] == "contract"}
    assert len(selected) == 234
    stats, stops, seen = defaultdict(Counter), defaultdict(Counter), {}
    limits = ("2000", "10000000")
    for r in rows(now):
        n, key = r["limit"], (r["image"], r["token"], r["property"])
        assert n in limits and (n, key) not in seen
        assert selected[key] == int(r["first"]) < int(r["work"])
        budget = int(r["work"]) > int(n)
        assert budget == (r["stage"] != "complete") == (r["result"] == "budget")
        assert (r["remaining"] != "-") == (r["result"] == "contract")
        assert r["result"] in ("possible", "budget", "contract", "coverage")
        assert int(r["links"]) == int(r["bodies"]) + int(r["reused"]) - 1
        assert bool(int(r["saved"])) == bool(int(r["reused"]))
        if n != limits[0]:
            assert not budget
            before = seen[limits[0], key]
            if before["result"] != "budget":
                assert before == dict(r, limit=limits[0])
        seen[n, key] = r
        c = stats[n, key[-1]]
        c[r["result"]] += 1
        for col in ("first", "work", "lookups", "links", "bodies", "reused", "saved"):
            c[col] += int(r[col])
        if r["result"] == "contract":
            stops[n, key[-1]].update(r["remaining"].split("|"))
    assert len(seen) == len(limits)*len(selected)
    for k in stats:
        print(*k, dict(stats[k]), dict(stops[k]))


if __name__ == "__main__":
    check(*map(Path, sys.argv[1:]))
