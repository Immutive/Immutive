"""Independent positive witnesses on the frozen HTTP and VSTest images.
python3 -B check_netstandard.py DOTNET_ROOT labels old-stored [new-stored]
labels contains entries.tsv, fields.tsv and leaves.tsv. Stored directories
contain witness.tsv and demand.tsv. No target code or external packages.
Trust selected valid, well-bound CIL and initialized direct entry. This is
a proof for particular leading instructions, not a general PE validator.
"""

import bisect
import csv
import hashlib
import sys
from collections import Counter, defaultdict
from pathlib import Path
from struct import calcsize, unpack_from

if not __debug__:
    raise SystemExit("Run with checks enabled")


def digest(b):
    return hashlib.sha256(b).hexdigest()


def families(dotnet):
    for group, folder, prefix, expected in (
        (
            "http",
            "shared/Microsoft.AspNetCore.App/10.0.16",
            ("Microsoft.AspNetCore.Http.",),
            "de747d93607950d5ad4c80629786a974fcdf3ba0a5e21ecfabf57ebfd0675264",
        ),
        (
            "vstest",
            "sdk/10.0.405",
            ("Microsoft.TestPlatform.", "Microsoft.VisualStudio.TestPlatform."),
            "800996d912bd5226830153303f5ac8b1dd8d34111b2da823d7ca351e61cda2e0",
        ),
    ):
        files = sorted(f for f in (dotnet / folder).glob("*.dll") if f.name.startswith(prefix))
        data = [(f, f.read_bytes()) for f in files]
        listing = "".join(f"{digest(b)}  {f.name}\n" for f, b in data)
        assert digest(listing.encode()) == expected
        for f, b in data:
            yield group, f.stem, PE(b)


# ECMA-335 metadata tables used by these exact images. No loading of assemblies.
class PE:
    def __init__(self, b):
        def one(pos, fmt="I"):
            return unpack_from("<" + fmt, b, pos)[0]

        h = one(60)
        assert b[h : h + 4] == b"PE\0\0"
        sections = one(h + 6, "H")
        opt = h + 24
        dirs = opt + (112 if one(opt, "H") == 0x20B else 96)
        sec = opt + one(h + 20, "H")

        def raw(v):
            for i in range(sections):
                r, begin, size, start = unpack_from("<IIII", b, sec + 8 + i * 40)
                if begin <= v < begin + size:
                    return start + v - begin
            raise ValueError(v)

        self.raw = raw
        cli = raw(one(dirs + 14 * 8))
        m = raw(one(cli + 8))
        assert b[m : m + 4] == b"BSJB"
        p = m + 16 + one(m + 12)
        streams = one(p + 2, "H")
        p += 4
        offsets = {}
        for i in range(streams):
            key = b[p + 8 : b.index(b"\0", p + 8)].decode("ascii")
            offsets[key] = m + one(p)
            p += 8 + ((len(key) + 4) // 4) * 4
        p = offsets["#~"]
        self.b = b
        self.strings = offsets["#Strings"]
        self.blobs = offsets["#Blob"]
        valid = one(p + 8, "Q")
        heaps = b[p + 6]
        p += 24
        sizes = [0] * 64
        for i in range(64):
            if valid & (1 << i):
                sizes[i] = one(p)
                p += 4
        self.n = sizes

        def index(*tables, bits=None):
            bits = (len(tables) - 1).bit_length() if bits is None else bits
            return "I" if max(sizes[z] for z in tables) >= 1 << (16 - bits) else "H"

        S, G, B = ("I" if heaps & (1 << z) else "H" for z in range(3))
        D = index(2, 1, 27)
        T = index(2)
        F = index(4)
        M = index(6)
        P = index(8)
        E = index(20)
        Y = index(23)
        schemas = [
            "H" + S + 3 * G,
            index(0, 26, 35, 1) + 2 * S,
            "I" + 2 * S + D + F + M,
            F,
            "H" + S + B,
            M,
            "IHH" + S + B + P,
            P,
            "HH" + S,
            T + D,
            index(2, 1, 26, 6, 27) + S + B,
            "H" + index(4, 8, 23) + B,
            index(6, 4, 1, 2, 8, 9, 10, 0, 14, 23, 20, 17, 26, 27, 32, 35, 38, 39, 40, 42, 44, 43)
            + index(6, 10, bits=3)
            + B,
            index(4, 8) + B,
            "H" + index(2, 6, 32) + B,
            "HI" + T,
            "I" + F,
            B,
            T + E,
            E,
            "H" + S + D,
            T + Y,
            Y,
            "H" + S + B,
            "H" + M + index(20, 23),
            T + 2 * index(6, 10),
            S,
            B,
            "H" + index(4, 6) + S + index(26),
            "I" + F,
            "II",
            "I",
            "IHHHHI" + B + 2 * S,
            "I",
            "III",
            "HHHHI" + B + 2 * S + B,
            "I" + index(35),
            "III" + index(35),
            "I" + S + B,
            "II" + 2 * S + index(38, 35, 39),
            "II" + S + index(38, 35, 39),
            2 * T,
            "HH" + index(2, 6) + S,
            index(6, 10) + B,
            index(42) + D,
        ]
        self.rows = []
        for i, fmt in enumerate(schemas):
            self.rows.append((p, calcsize("<" + fmt), "<" + fmt))
            p += self.rows[-1][1] * sizes[i]
        self.starts = [self.row(2, i)[-1] for i in range(1, sizes[2] + 1)]

    def text(self, pos):
        o = self.strings + pos
        return self.b[o : self.b.index(b"\0", o)].decode("utf8")

    def blob(self, pos):
        o = self.blobs + pos
        n = self.b[o]
        if n < 128:
            h = 1
        elif n < 192:
            h = 2
            n = ((n & 63) << 8) + self.b[o + 1]
        else:
            h = 4
            n = int.from_bytes(self.b[o : o + 4], "big") & 0x1FFFFFFF
        return self.b[o + h : o + h + n]

    def row(self, table, rid):
        assert rid and rid <= self.n[table], (table, rid, self.n[table])
        offset, size, fmt = self.rows[table]
        return unpack_from(fmt, self.b, offset + size * (rid - 1))


def compressed(it):
    h = next(it)
    if h < 128:
        return h
    if h < 192:
        return (h & 63) * 256 + next(it)
    assert h < 224
    return (h & 31) * 2**24 + next(it) * 2**16 + next(it) * 256 + next(it)


def signature(pe, sig, instance):
    it = iter(sig)

    def named():
        n = compressed(it)
        assert n % 4 < 2 and 0 < n // 4 <= pe.n[2 - n % 4]

    def shape(t, depth=0):
        assert depth < 32
        if 2 <= t <= 13:
            return "scalar"
        if t in (14, 28):
            return "reference"
        if t in (17, 18):
            named()
            return "default" if t == 17 else "reference"
        if t in (24, 25):
            return "native"
        if t == 29:
            return "vector" if shape(next(it), depth + 1) == "scalar" else "array-null"
        if t == 21:
            k = next(it)
            assert k in (17, 18)
            named()
            n = compressed(it)
            assert n > 0
            for _ in range(n):
                shape(next(it), depth + 1)
            return "default" if k == 17 else "class-null"
        raise ValueError("uncovered type")

    if next(it) != (32 if instance else 0):
        raise ValueError("header")
    count = compressed(it)
    result = next(it)
    types = ["void" if result == 1 else shape(result)]
    types.extend(shape(next(it)) for _ in range(count))
    assert next(it, None) is None
    simple = all(t in ("void", "scalar", "reference", "vector") for t in types)
    return count, count + 1 if simple else len(sig)


# Exact pre-field bytes on the independent cohort. No branch, dereference
# or call. A trailing ldarg.0 supplies this to ldfld. For stfld this is
# below exactly one value. stsfld does not need a receiver.
patterns = {
    0x7B: ("02", "0302", "0202", "020302"),
    0x7E: ("", "02"),
    0x7D: ("0203", "0204", "0214", "0215", "0216", "021ffe", "021ffd", "02230000000000000000"),
    0x80: ("14",),
}


def positive(pe, generics, fid, rid):
    rva, impl, flags, _, sig, _ = pe.row(6, rid)
    instance = not flags & 16
    if flags & 0x2400 or impl & ~0x348 or (rid * 2 + 1) in generics:
        return
    owner = bisect.bisect_right(pe.starts, rid)
    if instance and pe.row(2, owner)[0] & 128:
        return
    current = owner
    for depth in range(pe.n[2]):
        td = pe.row(2, current)
        if td[0] & 0x1030 or 2 * current in generics:
            return
        parent = td[3]
        if parent == 0 or parent % 4 == 2:
            return
        if parent % 4 == 1:
            break
        assert parent % 4 == 0
        current = parent // 4
    else:
        raise ValueError("cyclic")
    scope, name, ns = pe.row(1, parent // 4)
    if scope % 4 != 2 or (pe.text(ns), pe.text(name)) != ("System", "Object"):
        return
    ref = pe.row(35, scope // 4)
    if ref[:5] != (2, 0, 0, 0, 0) or ref[7] != 0:
        return
    if pe.text(ref[6]) != "netstandard" or pe.blob(ref[5]).hex() != "cc7b13ffcd2ddd51":
        return
    try:
        n, charge = signature(pe, pe.blob(sig), instance)
    except ValueError:
        return
    start = pe.raw(rva)
    b = pe.b
    if b[start] & 3 == 2:
        nbytes = b[start] >> 2
        start += 1
    else:
        assert b[start] & 3 == 3
        nbytes = unpack_from("<I", b, start + 4)[0]
        start += (b[start + 1] >> 4) * 4
    code = b[start : start + nbytes]
    for op, prefixes in patterns.items():
        for pre in prefixes:
            arg = bytes.fromhex(pre)
            if not code.startswith(arg + bytes([op])):
                continue
            p = len(arg)
            tok = unpack_from("<I", code, p + 1)[0]
            if tok >> 24 != 4:
                continue
            i = tok % 2**24
            if bisect.bisect_right(fid, i) != owner:
                continue
            shared, store = op in (126, 128), op in (125, 128)
            f = pe.row(4, i)[0]
            if f & 64 or store and f & 32 or bool(f & 16) != shared:
                continue
            assert shared or instance
            assert not arg.startswith(bytes.fromhex("02")) or n + instance >= 1
            if pre in ("0302", "020302", "0203"):
                assert n >= 1
            if pre == "0204":
                assert n >= 2
            path = 3 if op == 125 else 1 + p
            cost = 1 + depth + charge + n + 2 * path
            return "write" if store else "read", p, cost, tok, owner, pre


def key(r):
    return r["group"], r["image"], r["token"]


def rows(path):
    with path.open() as f:
        yield from csv.DictReader(f, delimiter="\t")


def main(dotnet, labels, old, new=None):
    # Select positive witnesses from PE bytes before reading any survey results.
    possible = {}
    for g, img, m in families(dotnet):
        generic = {m.row(42, j)[2] for j in range(1, m.n[42] + 1)}
        fid = [m.row(2, j)[4] for j in range(1, m.n[2] + 1)]
        for i in range(1, m.n[6] + 1):
            rva, _, flags, *_ = m.row(6, i)
            if rva and not flags & 0x800:
                possible[g, img, f"{0x06000000 + i:08X}"] = positive(m, generic, fid, i)
    print("PE", len(possible), Counter(v[0] for v in possible.values() if v))
    files = {
        "fields": "811c0e1ee59d11dcc2583f7ec1ffbc65cfe407df1a5ac9778f4bffe3f0041e49",
        "entries": "2c155335bf92ddf400a8682f2196f76d1df6ae709177aa2fdbd6bde63cfd9f46",
        "leaves": "555c3d529971c65ac858ebc48ff5932105b9a89624bae03edcee5761e9f2708f",
    }
    tables = {}
    for name, sha in files.items():
        path = labels / (name + ".tsv")
        assert digest(path.read_bytes()) == sha
        tables[name] = {key(r): r for r in rows(path)}
        assert tables[name].keys() == possible.keys()
    for mode, sha in (
        ("demand", "4b71346c05346250861a9005451724ed60e6eac4a366256b73534731badfd86b"),
        ("witness", "49363f27184dd2ff9eb6574ecea92e8ee0c6495873dd5b34b5ec80740d5aa583"),
    ):
        oldfile = old / (mode + ".tsv")
        assert digest(oldfile.read_bytes()) == sha
        counts = defaultdict(Counter)
        for a, b in zip(rows(oldfile), rows(new / (mode + ".tsv") if new else oldfile), strict=True):
            assert all(a[k] == b[k] for k in a if k not in ("extra", "matched", "result", "search", "offset"))
            k = key(a)
            if k[0] == "control" or a["search"] in ("found", "skipped"):
                assert a == b
                continue
            v = possible[k]
            q = a["property"]
            limit = int(a["limit"])
            hit = v and v[0] == q and int(a["work"]) + v[2] <= limit
            if hit:
                _, off, cost, tok, owner, pre = v
                f, e, leaf = (tables[x][k] for x in ("fields", "entries", "leaves"))
                assert a["truth"] != "T" and a["body-truth"] != "T"
                assert a["body"] == a["result"] == "Unknown"
                assert (
                    all(e[z + d + q] != "T" for z in ("", "more-", "derived-") for d in ("", "body-"))
                    and leaf[q] != "T"
                )
                field = f["op"] in (("Ldfld", "Ldsfld") if q == "read" else ("Stfld", "Stsfld"))
                if field:
                    assert int(f["field"], 16) == tok and int(f["offset"]) == off
                known = field or a["truth"] == "F"
                counts[limit, q]["known" if known else "outside"] += 1
                if new:
                    assert b["matched"] == ("1" if a["truth"] == "F" else "0"), (k, a, b)
                    assert b["result"] == "Refuted" and b["search"] == "found"
                    assert int(b["offset"]) == off and int(b["extra"]) == cost
            else:
                assert a["matched"] == b["matched"]
                assert a["result"] == b["result"] and a["offset"] == b["offset"], (k, a, b)
        print(mode, dict(counts))


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))
