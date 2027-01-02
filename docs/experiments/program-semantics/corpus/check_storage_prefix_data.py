"""Check direct inputs and instruction bytes for the fixed prefix study only."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
import sys

from check_calibration import require
from check_storage_leaves import key, rows
from check_storage_signatures import datasets


def compressed(s):
    n = next(s)
    if n < 128:
        return n
    if n < 192:
        return ((n & 63) << 8) + next(s)
    require(n < 224, n)
    return ((n & 31) << 24) + (next(s) << 16) + (next(s) << 8) + next(s)


def named(s):
    # TypeDefOrRefEncoded on the selected valid implementations
    n = compressed(s)
    require(n >= 4 and (n & 3) in (0, 1), n)
    return n


def typ(s, depth=0, result=False):
    require(depth < 32, depth)
    t = next(s)
    if result and t == 1:
        return (1,)
    if t in (0x11, 0x12):
        return (t, named(s))
    if t == 0x15:
        kind = next(s)
        require(kind in (0x11, 0x12), kind)
        name = named(s)
        count = compressed(s)
        require(count > 0, count)
        return (t, kind, name, tuple(typ(s, depth + 1) for _ in range(count)))
    if t == 0x14:
        item = typ(s, depth + 1)
        rank = compressed(s)
        require(rank > 0, rank)
        # Keep encoded lower bounds. We only need the encoded length.
        sizes = tuple(compressed(s) for _ in range(compressed(s)))
        bounds = tuple(compressed(s) for _ in range(compressed(s)))
        require(len(sizes) <= rank and len(bounds) <= rank, rank)
        return (t, item, rank, sizes, bounds)
    if t == 0x1d:
        return (t, typ(s, depth + 1))
    require(2 <= t <= 14 or t in (0x18, 0x19, 0x1c), t)
    return (t,)


def parse(p):
    b = bytes.fromhex(p["signature"])
    s = iter(b)
    instance = p["static"] == "False"
    require(next(s) == (32 if instance else 0), p)
    n = compressed(s)
    result = typ(s, result=True)
    args = [typ(s) for _ in range(n)]
    require(next(s, None) is None, p)
    for a in args:
        require(2 <= a[0] <= 14 or a[0] in (0x12, 0x1c) or vector(a), a)
    return result, args, instance, len(b)


def vector(a):
    return a[0] == 0x1d and 2 <= a[1][0] <= 13


def audit(p, offset):
    _, args, instance, _ = parse(p)
    require(not instance and vector(args[0]), p)
    code = bytes.fromhex(p["prefix"])
    require(0 < offset < len(code), p)
    # Independent fixed-cohort proof. All preceding bytes are single-byte
    # pushes. Pick a fresh, zeroed length-one vector; all other arguments get
    # null or zero. Read the operands backwards, ignoring lower stack values.
    prior = code[:offset]
    require(all(2 <= op < 2 + min(len(args), 4) or 0x15 <= op <= 0x1e for op in prior), p)
    if code[offset] == 0x8e:
        require(prior[-1] == 2, p)
        return "ldlen"
    require(len(prior) >= 2 and prior[-2] == 2, p)
    require(prior[-1] == 0x16 or (prior[-1] == 3 and args[1] == (8,)), p)
    require((code[offset], args[0][1]) in ((0x98, (12,)), (0x99, (13,))), p)
    return "ldelem.r4" if code[offset] == 0x98 else "ldelem.r8"


def check_examples():
    p = {"signature": "0002011D0D08", "static": "True", "prefix": "020399"}
    require(audit(p, 2) == "ldelem.r8" and audit(dict(p, prefix="03028E"), 2) == "ldlen", p)
    for change in (dict(prefix="021799"), dict(prefix="030399"), dict(prefix="020398"),
                   dict(prefix="28028E"), dict(signature="0002011D0D0D"), dict(prefix="02038E")):
        try:
            audit(dict(p, **change), 2)
        except ValueError:
            continue
        raise ValueError(change)


def inspect(base, expected, digest):
    paths = [base / (f + ".tsv") for f in ("signatures", "demand", "fields", "prefix-data")]
    for path, h in zip(paths, (*expected, digest), strict=True):
        require(hashlib.sha256(path.read_bytes()).hexdigest() == h, path)
    signature, demand, fields, data = paths
    sig = {key(r): r for r in rows(signature)}
    hits = {key(r): r for r in rows(fields)}
    meta = {key(r): r for r in rows(data)}
    require(sig.keys() == hits.keys() == meta.keys(), "Different entry sets")
    old = Counter()
    sample = defaultdict(list)
    for r in rows(demand):
        g, image, token = k = key(r)
        if g == "control" or r["limit"] != "2000":
            continue
        a, h, p = sig[k], hits[k], meta[k]
        field = h["op"] in (("Ldfld", "Ldsfld") if r["property"] == "read" else ("Stfld", "Stsfld"))
        if r["result"] == "Refuted" and not field and r["matched"] != "1":
            require(r["property"] == "read" and h["op"] == "?" and h["entry"] == "static", r)
            require(a["owner"] == "True" and a["generic"] == "False", a)
            op = audit(p, int(r["offset"]))
            print(image, token, r["offset"], op)
            old[image, op] += 1
        if (r["property"] != "read" or r["result"] != "Unknown" or r["reason"] == "budget" or
                not (field or r["truth"] == "F") or a["owner"] != "True" or a["header"] != "True" or
                a["result"] != "False" or a["arguments"] != "True"):
            continue
        require(field and a["generic"] == "False" and r["search"] == "Unsupported direct-entry type", r)
        result, args, _, size = parse(p)
        kind = {0x11: "value", 0x14: "array", 0x15: "constructed", 0x1d: "vector"}[result[0]]
        offset = int(h["offset"])
        # Conservative number of logical charges for the proposed rule.
        extra = 1 + size + 2*(offset + 1) + len(args)
        sample[g].append((image, kind, result, extra, int(r["work"]) + extra))
    print("audit", dict(old))
    for group, records in sample.items():
        names = Counter(i for i, *_ in records)
        kinds = Counter(kind for _, kind, *_ in records)
        roots = Counter((i, res[1:3]) for i, kind, res, *_ in records if kind == "constructed")
        types = Counter((i, res) for i, _, res, *_ in records)
        print(group, len(records), "by image", dict(names), "by form", dict(kinds))
        print("constructed roots", len(roots), "largest", roots.most_common(1))
        print("exact encodings", len(types), "largest", types.most_common(1))
        print("max extra", max(r[3] for r in records), "max total", max(r[4] for r in records),
              "within", sum(r[4] <= 2000 for r in records))
    return sum(old.values()), {g: len(v) for g, v in sample.items()}


if __name__ == "__main__":
    check_examples()
    require(len(sys.argv) == 3, "Expected known and extra directories")
    require(inspect(Path(sys.argv[1]), datasets["known"],
                    "02c53468a7a4dbb069cd704af2cee38268a48155e387fec917071166cefc9473")
            == (16, {"fixed": 618, "calibration": 23}), "Known cohort mismatch")
    require(inspect(Path(sys.argv[2]), datasets["extra"],
                    "00b3ccf44c8f8a9f16d10331e886261c0b708954e8a9febb0aac3cfce87c6a14")
            == (0, {"validation": 47}), "Extra cohort mismatch")
