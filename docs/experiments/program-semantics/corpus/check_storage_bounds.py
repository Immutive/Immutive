"""How much can rechecking the existing answers alone change the useful count?"""

from collections import Counter, defaultdict
import hashlib
from pathlib import Path
from statistics import mean
import sys

from check_calibration import require
from check_storage_budget import classify, score
from check_storage_leaves import key, rows

# Independent entries/leaf/field labels, ordinary/light answers, and origin strata.
# No cross-family pooling. The last pair of families uses only the stored CIL model.
pins = {
    "known": (
        "0e5c7e8b522ab325ba529b0a6463b4b91ca8b4b7aa800b2110fa6435130362dd",
        "71ae96c692b314ec1d2c70e4587487c9ea9e5caa62af14e49286edd5ae8afd73",
        "ebe7fb3c74889d2e8ab1a02d234aa591a2ba84081619dbad58e6bc00859826b4",
        "5296d7388cc17f2ed0c6cc0aef28ac1e9bcd7c5b9765c98f726a88324156ea62",
        "7d5699607b3e113312b8b426f36ac39613fe127592cfdd6eff098047e5f18f8c",
        "c0aef880a2d96534eeb3545b8e6ed39dfd84014b7ae8768a3b018b5e32c3fcee",
    ),
    "extra": (
        "fe94ede4295dabd874cec31deffdf984491590aa97d88f073c7bc838ebea901e",
        "b9eed3488ee4a4a358feff4e296669c99bf73579dce2141a9e16b8d8a672c23c",
        "e1cf3a511943c7b496a971bed14bb54a847e0f86ead8df10102e8f65c4f99dc3",
        "3b182fe5405e15f2e6072f33d9250c6b28fb794605c0dcf353a35a2691bc8cdf",
        "bdce57a8fdd77c5afffa9d058b5d7517d67bf62713203df9bd29ce8a3e4522d9",
        "473780d8180b7eefdcc3890da7fcb643d3c64b8f32065d870e72b3ec5fa5f3b1",
    ),
    "stored": (
        "2c155335bf92ddf400a8682f2196f76d1df6ae709177aa2fdbd6bde63cfd9f46",
        "555c3d529971c65ac858ebc48ff5932105b9a89624bae03edcee5761e9f2708f",
        "811c0e1ee59d11dcc2583f7ec1ffbc65cfe407df1a5ac9778f4bffe3f0041e49",
        "c2d8c56344183e8891d8cc73c8fc3bd6b1441aeeb42331ea817870d73f1e1f8a",
        "c76415d6299f59b67396dbe233d837bbda3b66ef441c9f417097251104d87787",
        "64eedbe56827d6886671cae0292b0e1542108de470869bf125705c2e550e9938",
    ),
}


def stop(search):
    if "direct-entry" in search:
        return "entry"
    if not search.startswith("Unresolved prefix at IL_"):
        return "other"
    op = search.split(": ")[1]
    if op in ("Call", "Calli", "Callvirt", "Jmp", "Newobj"):
        return "call"
    stem = op.removesuffix("_s").removesuffix("_un")
    if stem in ("Br", "Brtrue", "Brfalse", "Beq", "Bne", "Blt", "Bgt", "Ble", "Bge", "Switch", "Leave"):
        return "branch"
    return "prefix"


def pair_bounds(pairs, origins):
    """No change in either summary verdict. Keep any existing first event."""
    counts = defaultdict(Counter)
    by_image = defaultdict(Counter)
    by_type = defaultdict(Counter)
    for (g, image, token), pair in pairs.items():
        require(pair.keys() == {"read", "write"}, pair)
        a, b = pair.values()
        require(a[1:] == b[1:], pair)
        _, search, work, eligible = a
        missing = 2 - int(a[0]) - int(b[0])
        c = counts[g]
        c["n"] += 2
        c["U"] += 2 - missing
        c[missing] += 1
        if not missing:
            continue
        if search == "found":
            require(missing == 1, pair)
            c["opposite"] += 1
        elif search == "skipped":
            require(not eligible or work == 2000, pair)
            c["skipped"] += 1
        else:
            require(eligible and work < 2000, pair)
            bucket = stop(search)
            c[bucket] += 1
            c["available"] += 1
            for key in ("available", bucket):
                by_image[g, key][image] += 1
                by_type[g, key][image, origins[g, image, token]["owner"]] += 1
    for g, c in sorted(counts.items()):
        capacity = c["available"]
        require(c[1] + c[2] == c["opposite"] + c["skipped"] + capacity, c)
        require(c["n"] - c["U"] == c[1] + 2 * c[2], c)
        print(
            "pairs",
            g,
            "one-missing",
            c[1],
            "both-missing",
            c[2],
            "opposite",
            c["opposite"],
            "skipped",
            c["skipped"],
        )
        for key in ("call", "branch", "prefix", "entry", "other", "available"):
            ceiling = c["U"] + c[key]
            print(
                "capacity",
                g,
                key,
                c[key],
                "largest-image",
                max(by_image[g, key].values(), default=0),
                "largest-type",
                max(by_type[g, key].values(), default=0),
                "ceiling",
                ceiling,
                round(100 * ceiling / c["n"], 2),
                "missing-80/95",
                *(max(0, (c["n"] * t + 99) // 100 - ceiling) for t in (80, 95)),
            )


def compare(group, labels, output, origin):
    files = [labels / (m + ".tsv") for m in ("entries", "leaves", "fields")]
    files.extend(output / (m + ".tsv") for m in ("witness", "demand"))
    files.append(origin)
    for path, expected in zip(files, pins[group], strict=True):
        with path.open("rb") as stream:
            require(hashlib.file_digest(stream, "sha256").hexdigest() == expected, path)
    entries, calls, fields, origins = ({key(r): r for r in rows(p)} for p in (*files[:3], files[-1]))
    require(entries.keys() == calls.keys() == fields.keys() == origins.keys(), "Cohorts")
    results = defaultdict(Counter)
    missing = defaultdict(Counter)
    owners = defaultdict(Counter)
    pairs = defaultdict(dict)
    for mode, path in zip(("usual", "demand"), files[3:5], strict=True):
        seen = set()
        for r in rows(path):
            g, image, _ = k = key(r)
            if g == "control":
                continue
            q, b = r["property"], int(r["limit"])
            require((k, q, b) not in seen and q in ("read", "write") and b in (256, 2000), k)
            seen.add((k, q, b))
            full, local = classify(r, entries, calls)
            verdict = score(r, full, local)
            e = fields[k]
            field = e["op"] in (("Ldfld", "Ldsfld") if q == "read" else ("Stfld", "Stsfld"))
            hit = r["result"] == "Refuted"
            if hit and field:
                require(r["offset"] == e["offset"], (r, e))
            lower = verdict in ("proved", "partial", "refuted") or hit and field
            upper = r["result"] != "Unknown" or r["body"] == "Proved"
            require(not lower or upper, r)
            if mode == "demand" and b == 2000:
                pairs[k][q] = (upper, r["search"], int(r["work"]), int(r["cuts"]) >= 0)
            c = results[g, mode, b, image, q]
            c["n"] += 1
            c["L"] += lower
            c["U"] += upper
            if upper and not lower:
                c[{"Proved": "proof", "Refuted": "witness", "Unknown": "body"}[r["result"]]] += 1
            if not upper:
                reason = r["reason"]
                require(reason in ("site", "site+gap", "budget", "unsupported"), r)
                c[reason] += 1
                if mode == "demand" and b == 2000:
                    # A search is shared by both questions. It can find only the opposite event.
                    barrier = r["search"].split(" at IL_")[0]
                    if barrier == "found":
                        barrier = "opposite event"
                    missing[g, q][barrier] += 1
                    owners[g, q][image, origins[k]["owner"]] += 1
        require(len(seen) == 4 * len(entries), mode)
    for (g, q), counts in sorted(missing.items()):
        print("missing", g, q, counts.most_common(10), "largest owner", owners[g, q].most_common(1))
    pair_bounds(pairs, origins)
    return results


def report(results):
    columns = "n L U proof witness body site site+gap budget unsupported".split()
    print("group mode budget property", *columns, "equal-image-L% equal-image-U%")
    for g, m, b in sorted({k[:3] for k in results}):
        for prop in ("read", "write", "both"):
            images = defaultdict(Counter)
            for cell, c in results.items():
                if cell[:3] == (g, m, b) and prop in ("both", cell[4]):
                    images[cell[3]].update(c)
            for c in images.values():
                require(c["U"] == c["L"] + c["proof"] + c["witness"] + c["body"], c)
                require(c["n"] == c["U"] + c["site"] + c["site+gap"] + c["budget"] + c["unsupported"], c)
            all_rows = sum(images.values(), Counter())
            print(
                g,
                m,
                b,
                prop,
                *(all_rows[k] for k in columns),
                *(round(mean(100 * c[k] / c["n"] for c in images.values()), 2) for k in ("L", "U")),
            )


if __name__ == "__main__":
    _, group, labels, output, origin = sys.argv
    report(compare(group, Path(labels), Path(output), Path(origin)))
