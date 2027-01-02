"""Cross-check image, entry eligibility, declaration and the stage of each cutoff."""
from collections import Counter, defaultdict
from pathlib import Path
import sys

from check_netstandard import PE, digest, rows
from declared_reference import declared, index, instruction
from expected_calls import images

OUTCOMES = {"possible", "contract", "coverage", "open", "budget"}


def cohort(sdk, math):
    b = math.read_bytes()
    assert digest(b) == "cfa23b035149aeab742f89202e316955cc770d6387a5f0f872335dc8f310522a"
    yield "fixed", "MathNet.Numerics", PE(b)
    yield from images(sdk)


def check(sdk, math, observed, log):
    prior = {}
    lines = log.read_text().splitlines()
    assert lines[0].startswith("emit_ms=")
    selected = {}
    for line in lines[1:]:
        if line.startswith("selected "):
            _, name, count = line.split()
            selected[name] = int(count)
            continue
        phase, group, name, count = line.split("\t")
        assert phase == "image" and (group, name) not in prior
        prior[group, name] = int(count)
        if group in ("validation", "http", "vstest"):
            assert selected.pop(name) == int(count)
    assert len(prior) == 44 and not selected
    data = {}
    for r in rows(observed):
        key = r["group"], r["image"], r["token"]
        assert key not in data
        data[key] = r
    assert len(data) == 72608
    result, target, root_stats = defaultdict(Counter), defaultdict(Counter), defaultdict(Counter)
    states = defaultdict(Counter)
    for g, i, pe in cohort(sdk, math):
        ids = [f"{0x06000000+t:08X}" for t in range(1, pe.n[6]+1)
               if pe.row(6, t)[0] and not pe.row(6, t)[2] & 0x800]
        assert prior.pop((g, i)) == len(ids)
        model = "StoredIL" if g in ("http", "vstest") else "ImplementationIL"
        tables = index(pe)
        for t in ids:
            r = data.pop((g, i, t))
            assert r["model"] == model
            cost = sum(int(r[k] or 0) for k in ("root", "lookup", "body", "join"))
            assert r["reason"] and (r["reason"] == "Work limit") == (cost > 2000)
            root_stats[g]["entries"] += 1
            root_stats[g]["root-limit"] += int(r["root"]) > 2000
            selected = any(r[q] in OUTCOMES for q in ("read", "write"))
            assert selected == bool(r["caller"]) == bool(r["lookup"])
            if selected:
                assert r["count"] == "1" and r["offset"] and r["operand"]
                caller, operand = (int(r[f], 16) for f in ("caller", "operand"))
                op = instruction(pe, caller, int(r["offset"]), operand)
                origin, candidate, why = declared(pe, tables, op, operand)
                stopped = int(r["root"]) + int(r["lookup"]) > 2000
                if stopped:
                    assert not r["candidate"] and not r["body"]
                    root_stats[g]["lookup-limit"] += 1
                else:
                    assert candidate == (r["candidate"] or "-"), (r, candidate, why)
                    root_stats[g]["candidate" if r["candidate"] else "declined"] += 1
                root_stats[g]["nested"] += r["caller"] != t
                root_stats[g]["selected"] += 1
                if r["candidate"]:
                    assert r["body"]
                    target[g, "all"][i, candidate] += 1
            else:
                assert not any(r[k] for k in ("candidate", "operand", "body", "join", "remaining"))
            for q in ("read", "write"):
                x = r[q]
                assert x in OUTCOMES | {"excluded", "site", "incomplete", "other"}
                if x in OUTCOMES:
                    assert (cost > 2000) == (x == "budget")
                    assert (x in ("coverage", "contract", "possible")) == bool(r["remaining"])
                    if x in ("coverage", "contract"):
                        assert (x == "coverage") == (r["remaining"] == "0")
                    if x == "coverage":
                        target[g, q][i, candidate] += 1
                    states[q, origin, why][x] += 1
                if x == "excluded":
                    assert r["count"] == "0"
                if x == "incomplete":
                    assert not r["count"]
                result[g, q][x] += 1
    assert not data and not prior
    for g, c in root_stats.items():
        print("roots", g, dict(c))
        for q in ("read", "write"):
            assert sum(result[g, q].values()) == c["entries"]
            print("result", g, q, dict(result[g, q]))
        for q in ("all", "read", "write"):
            freq = target[g, q]
            print("targets", g, q, sum(freq.values()), len(freq), freq.most_common(1))
    for k in sorted(states):
        print("origins", *k, dict(states[k]))


if __name__ == "__main__":
    check(*map(Path, sys.argv[1:]))
