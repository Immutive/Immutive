"""Measure concentration without changing the frozen reference answers or membership."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
from statistics import mean
import sys

from check_calibration import require
from check_storage_leaves import key, rows
from check_storage_prefix_data import compressed, typ, vector

# Origins, independent field labels, then the validated demand outputs for #712 and #713, plus raw signature bytes.
frozen = {
    "known": (
        "c0aef880a2d96534eeb3545b8e6ed39dfd84014b7ae8768a3b018b5e32c3fcee",
        "ebe7fb3c74889d2e8ab1a02d234aa591a2ba84081619dbad58e6bc00859826b4",
        "321c025b0c494375e8801d569317cb818e76cd9b2264b41a7600c1c91157a8d9",
        "03fc6a1e32550db4430c3e4674d479d3dd8db7d358f10f29d4a8c9822c666d11",
        "02c53468a7a4dbb069cd704af2cee38268a48155e387fec917071166cefc9473"),
    "extra": (
        "473780d8180b7eefdcc3890da7fcb643d3c64b8f32065d870e72b3ec5fa5f3b1",
        "e1cf3a511943c7b496a971bed14bb54a847e0f86ead8df10102e8f65c4f99dc3",
        "15ea4f003c7c85ae7e5135f0e87800588da59144bab5c839016b27e43d2bd33b",
        "c50a363538ecc4390605f73b5eb15a4a616379405f7e57a302b22fa111fe96bf",
        "00b3ccf44c8f8a9f16d10331e886261c0b708954e8a9febb0aac3cfce87c6a14"),
}


def index(path):
    result = {}
    for r in rows(path):
        require(key(r) not in result, key(r))
        result[key(r)] = r
    return result


def missing_input(p):
    # Describe obstacles on this data, without assuming that a concrete
    # argument can be constructed or that the prefix will execute.
    s = iter(bytes.fromhex(p["signature"]))
    require(next(s) in (0x00, 0x20), p)
    n = compressed(s)
    typ(s, result=True)
    kinds = set()
    for _ in range(n):
        try:
            a = typ(s)
        except ValueError as e:
            # Stop at the first managed pointer, including when there
            # may be more barriers in the rest of this signature.
            require(e.args == (16,), (p, e.args))
            return "byref"
        if 2 <= a[0] <= 14 or a[0] in (0x12, 0x1c) or vector(a):
            continue
        if a[0] == 0x15:
            kinds.add("generic-value" if a[1] == 0x11 else "generic-ref")
        else:
            kinds.add({0x11: "value", 0x1d: "vector", 0x14: "array", 0x18: "native", 0x19: "native"}[a[0]])
    require(kinds and next(s, None) is None, p)
    return "+".join(sorted(kinds))


def report(group, prop, mark, data):
    # Each entry with an independently known false absence assertion has one vote.
    # Equally weighted images and declaring types exclude zero-denominator clusters.
    print(group, prop, mark, "verified", sum(r["old"] for r in data),
          sum(r["new"] for r in data), "false", len(data))
    if not data:
        print("undefined")
        return
    for label in ("image", "owner", "field"):
        clusters = defaultdict(list)
        for r in data:
            clusters[r[label]].append(r)
        if label != "field":
            print(label, len(clusters), *(round(100 * mean(mean(r[v] for r in c)
                  for c in clusters.values()), 3) for v in ("old", "new")))
        gains = Counter(r[label] for r in data if not r["old"] and r["new"])
        if gains:
            largest = max(gains.values())
            ties = sorted(k for k, n in gains.items() if n == largest)
            rest = [r for r in data if r[label] != ties[0]]
            print("omit", label, ties[0], "tied", len(ties), "removed gains", largest,
                  "remaining", len(rest), sum(r["old"] for r in rest), sum(r["new"] for r in rest),
                  "gains", gains.total() - largest)
    pending = [r for r in data if not r["new"]]
    print("remaining", Counter(r["search"] for r in pending).most_common(8))
    print("input", Counter(r["input"] for r in pending if r["input"]))
    print("valueBase", Counter((r["valueBase"], r["attribute"]) for r in pending
          if r["search"] == "Unresolved direct-entry base type" and r["entry"] == "cell"))


def compare(cohort, *files):
    for path, digest in zip(files, frozen[cohort], strict=True):
        with Path(path).open("rb") as f:
            require(hashlib.file_digest(f, "sha256").hexdigest() == digest, path)
    origins, fields = (index(p) for p in files[:2])
    signatures = index(files[4])
    require(origins.keys() == fields.keys() == signatures.keys(), "Different entries")
    seen = set()
    result = defaultdict(list)
    for old, new in zip(rows(files[2]), rows(files[3]), strict=True):
        require(list(old.values())[:13] == list(new.values())[:13], (old, new))
        if old["limit"] != "2000" or old["group"] == "control":
            continue
        k, prop = key(old), old["property"]
        o, f = origins[k], fields[k]
        require((k, prop) not in seen and prop in ("read", "write"), k)
        seen.add((k, prop))
        require(o["attribute"] in ("present", "absent", "unknown"), o)
        field = f["op"] in (("Ldfld", "Ldsfld") if prop == "read" else ("Stfld", "Stsfld"))
        if not field and old["truth"] != "F":
            continue

        def verified(r):
            if field and r["result"] == "Refuted":
                require(r["offset"] == f["offset"], r)
                return True
            return r["matched"] == "1"

        a, b = verified(old), verified(new)
        require(not a or b, old)
        require(a or not b or (field and f["field"] != "00000000"), new)
        shape = missing_input(signatures[k]) if new["search"] == "Unsupported direct-entry type" else None
        result[k[0], prop].append(dict(image=k[1], owner=(k[1], o["owner"]), field=(k[1], f["field"]),
                                     old=a, new=b, attribute=o["attribute"], valueBase=o["valueBase"],
                                     entry=f["entry"], search=new["search"], input=shape))
    require(len(seen) == 2 * len(origins), "Missing entries")
    for g in sorted({k[0] for k in origins}):
        for prop in ("read", "write"):
            data = result[g, prop]
            report(g, prop, "all", data)
            for mark in ("present", "absent", "unknown"):
                report(g, prop, mark, [r for r in data if r["attribute"] == mark])


if __name__ == "__main__":
    compare(*sys.argv[1:])
