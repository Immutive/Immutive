"""Validate receiver selection, old paths, preparation and attribution separately."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
import sys

from check_calibration import require
from check_storage_leaves import key, rows


def pinned(path, sha):
    with Path(path).open("rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() == sha, path)
    return rows(Path(path))


def costs(log):
    fees = {}
    with open(log) as f:
        for line in f:
            if not line.startswith("index\t"):
                continue
            _, group, image, n, work, allocated, elapsed = line.rstrip().split("\t")
            k = group, image, n
            require(k not in fees and 0 < int(work) <= 50000 and int(allocated) > 0, k)
            fees[k] = int(work), int(allocated), float(elapsed)
    require(len(fees) == 88, len(fees))
    for n in ("256", "2000"):
        sample = [v for k, v in fees.items() if k[2] == n]
        require(len(sample) == 44, n)
        print(n, "index work/bytes/ms (total,max)", [(sum(v), max(v)) for v in zip(*sample)])
    return fees


def match(e, r):
    for col in ("property", "kind", "receiver", "field"):
        require(r[col] == e[col], (e, r))
    points = [part.split(":") for part in r["path"].split(",")]
    require(points[0] == [r["token"], "0"] and points[-1] == [e["target"], e["offset"]], r)
    outside = [i for i, (m, _) in enumerate(points) if m != r["token"]]
    if e["call"] == "-1":
        require(not outside, r)
    else:
        require(outside and points[outside[0]-1] == [r["token"], e["call"]] and
                points[outside[0]] == [e["target"], "0"] and
                all(m == e["target"] for m, _ in points[outside[0]:]), r)


def measure(data, log, trace, labels, *files):
    expected = {key(r): r for r in pinned(labels,
                "f6e0d4800585719548b146891162ccb9fd4f2d1f849cd2be691e979c52a250b0")}
    original = pinned(trace, "4b682ea0fc268c9d96216e4ea05d835848f468541fd36cd957edf0c1455fb56e")
    origins = {}
    for file, sha in zip(files, (
            "c0aef880a2d96534eeb3545b8e6ed39dfd84014b7ae8768a3b018b5e32c3fcee",
            "473780d8180b7eefdcc3890da7fcb643d3c64b8f32065d870e72b3ec5fa5f3b1",
            "64eedbe56827d6886671cae0292b0e1542108de470869bf125705c2e550e9938"), strict=True):
        for r in pinned(file, sha):
            origins[key(r)] = r
    require(len(origins) == 72608 and len(expected) == 879, "population")
    fees = costs(log)
    stats = defaultdict(Counter)
    images = defaultdict(Counter)
    owners = defaultdict(set)
    stops = defaultdict(Counter)
    for r, old in zip(rows(Path(data)), original, strict=True):
        k = key(r)
        g, image, token = k
        n = r["limit"]
        require(k == key(old) and r["work"] == old["work"] and n == old["limit"], r)
        require(int(r["preparation"]) == fees[g, image, n][0], r)
        work = int(r["work"]) + int(r["extra"])
        c = stats[n, g]
        c["entries"] += 1
        reason = r["reason"]
        require((work > int(n)) == (reason == "Work limit"), r)
        if old["reason"] == "found":
            require(k not in expected and all(r[col] == v for col, v in old.items()), r)
            c["kept"] += 1
        elif reason == "found":
            c["new-" + r["property"]] += 1
            if k not in expected:
                c["unlabelled"] += 1
                continue
            e = expected[k]
            match(e, r)
            require(origins[k]["owner"] == e["owner"], k)
            c[e["kind"]] += 1
            c["max"] = max(c["max"], work)
            if n == "2000":
                images[e["kind"], origins[k]["attribute"]][image] += 1
                owners[e["kind"]].add((image, e["owner"]))
        else:
            require(not r["kind"] and not r["receiver"] and r["path"] == "-", r)
            if k in expected:
                require(n == "256" and reason == "Work limit", (r, expected[k]))
                c["missed"] += 1
            if reason == "Work limit":
                c["budget"] += 1
            stops[n, g][reason] += 1
    for n in ("256", "2000"):
        require(sum(c["ExactObject"] + c["LocalAddress"] + c["missed"]
                    for k, c in stats.items() if k[0] == n) == len(expected), n)
    for k, c in sorted(stats.items()):
        print(*k, dict(c), stops[k].most_common(2))
    for k, c in sorted(images.items()):
        print(*k, sum(c.values()), c.most_common(3))
    print("distinct owners", {k: len(v) for k, v in owners.items()})


if __name__ == "__main__":
    measure(*sys.argv[1:])
