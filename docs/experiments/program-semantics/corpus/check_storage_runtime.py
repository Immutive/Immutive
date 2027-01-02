"""First use of two runtime families. Compare against the frozen positive rules."""
from collections import Counter, defaultdict
from pathlib import Path
from statistics import mean
import sys

from check_netstandard import PE, digest, rows
from expected_calls import witnesses as calls
from expected_receivers import witnesses as receivers

PIN = "86eeed259ad6945002738a0e84847ac4b3a151411419af8f90a957f08f823f75"
MODES = ("local", "call", "prepared")
LIMITS = ("256", "2000")


def reference(root):
    folder = root / "shared/Microsoft.NETCore.App/10.0.16"
    paths = sorted(p for p in folder.glob("*.dll") if p.name == "System.Collections.dll" or
                   p.name.startswith(("System.Collections.", "System.Text.")))
    files = [(p, p.read_bytes()) for p in paths]
    assert len(files) == 11 and digest("".join(f"{digest(b)}  {p.name}\n" for p, b in files).encode()) == PIN
    population, labels = {}, {}
    for p, data in files:
        image = p.stem
        pe = PE(data)
        population[image] = [f"{0x06000000+i:08X}" for i in range(1, pe.n[6]+1)
                             if pe.row(6, i)[0] and not pe.row(6, i)[2] & 0x800]
        for token, prop, pos, target, pc, field in calls(pe):
            assert (image, token) not in labels
            labels[image, token] = ("call", prop, None, None, pos, target, pc, field)
        for token, prop, kind, _, receiver, _, pos, target, pc, field in receivers(pe):
            assert (image, token) not in labels
            labels[image, token] = ("prepared", prop, kind, receiver, pos, target, pc, field)
    return population, labels


def match(r, label):
    mode, prop, kind, receiver, pos, target, pc, field = label
    assert r["property"] == prop and r["field"] == field, (label, r)
    points = [item.split(":") for item in r["path"].split(",")]
    assert points[0] == [r["token"], "0"] and points[-1] == [target, str(pc)], (label, r)
    if kind is not None:
        assert r["kind"] == kind and r["receiver"] == receiver, (label, r)
    if pos >= 0:
        i = next(i for i, point in enumerate(points) if point[0] != r["token"])
        assert points[i-1] == [r["token"], str(pos)] and points[i] == [target, "0"], r
        assert all(point[0] == target for point in points[i:]), r


def measure(root, data, prep):
    population, labels = reference(root)
    print("population", {k: len(v) for k, v in population.items()})
    print("positive checks", Counter((r[0], r[1]) for r in labels.values()))
    prepared = {}
    for line in prep.read_text().splitlines():
        image, n, count, work, reason, allocated, ms = line.split("\t")
        assert int(count) == len(population[image]) and (image, n) not in prepared and n in LIMITS
        prepared[image, n] = reason
        print("index", image, n, count, work, reason, allocated, ms)
    assert len(prepared) == 22
    stats = defaultdict(Counter)
    stops = defaultdict(Counter)
    expected = ((i, t, n, mode) for i, tokens in population.items() for n in LIMITS for t in tokens for mode in MODES)
    for r, (i, t, n, mode) in zip(rows(data), expected, strict=True):
        assert (r["image"], r["token"], r["limit"], r["mode"]) == (i, t, n, mode)
        g = "text" if i.startswith("System.Text.") else "collections"
        reason = r["reason"]
        assert (int(r["work"]) + int(r["extra"]) > int(n)) == (reason == "Work limit"), r
        c = stats[n, mode, i]
        c["entries"] += 1
        assert (reason == "found") == (r["property"] != "-") and reason
        for q in ("read", "write"):
            assert r[q] in ("Proved", "Refuted", "Unknown") and (r[q] == "Refuted") == (r["property"] == q)
            c[r[q] + "-" + q] += 1
        if reason == "Work limit":
            c["budget"] += 1
        if reason != "found":
            stops[n, mode, g][reason.split(" at IL_")[0]] += 1
        label = labels.get((i, t))
        if label:
            for q in ("read", "write"):
                if q == label[1]:
                    assert r[q] != "Proved", r
            if r["property"] != "-":
                match(r, label)
                c[label[0] + "-matched"] += 1
            elif MODES.index(mode) >= MODES.index(label[0]):
                c["missed"] += 1
                print("miss", i, t, n, mode, reason)
    for n in LIMITS:
        for mode in MODES:
            for g in ("collections", "text", "all"):
                group = [stats[n, mode, i] for i in population if population[i] and
                         (g == "all" or (g == "text") == i.startswith("System.Text."))]
                total = sum(group, Counter())
                rates = [100*(1-(c["Unknown-read"]+c["Unknown-write"])/(2*c["entries"])) for c in group]
                print(n, mode, g, dict(total), "image mean answered", round(mean(rates), 2) if rates else "-")
                if mode == "prepared" and g != "all":
                    print("stops", stops[n, mode, g].most_common(4))
    for i, tokens in population.items():
        print("per image", i, len(tokens), dict(stats["2000", "prepared", i]))


if __name__ == "__main__":
    measure(*map(Path, sys.argv[1:]))
