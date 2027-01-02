"""Repeat the fixed two-family survey under two explicitly different code models."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
from statistics import mean
import subprocess
import sys

from check_calibration import require
from check_storage_budget import classify, score
from check_storage_leaves import rows, key
from check_storage_refinement import pairs


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def inputs(root):
    for group, subdir, prefixes, count, expected in [
        ("http", "shared/Microsoft.AspNetCore.App/10.0.16", ("Microsoft.AspNetCore.Http",),
         7, "de747d93607950d5ad4c80629786a974fcdf3ba0a5e21ecfabf57ebfd0675264"),
        ("vstest", "sdk/10.0.405", ("Microsoft.TestPlatform", "Microsoft.VisualStudio.TestPlatform"),
         10, "800996d912bd5226830153303f5ac8b1dd8d34111b2da823d7ca351e61cda2e0")
    ]:
        members = [(p, digest(p)) for p in sorted((root / subdir).glob("*.dll"))
                   if any(p.name.startswith(s + ".") for s in prefixes)]
        listing = "".join(f"{h}  {p.name}\n" for p, h in members)
        require(len(members) == count and hashlib.sha256(listing.encode()).hexdigest() == expected, group)
        for p, h in members:
            yield from (group, str(p), h)


def generate(driver, root, work):
    args = list(inputs(root))
    for model in ("default", "stored"):
        dest = work / model
        dest.mkdir(parents=True, exist_ok=True)
        for mode in ("witness", "demand"):
            with (dest / (mode + ".tsv")).open("wb") as out, (dest / (mode + ".err")).open("wb") as err:
                subprocess.run(["dotnet", driver, "--storage-images", model, mode, *args],
                               stdout=out, stderr=err, check=True)


# Compare defaults byte for byte. A different observation shares only the
# entry, budget and independent CIL labels, not the summary or work columns.
def compare(base, work):
    files = {}
    for name, expected in [
        ("entries", "2c155335bf92ddf400a8682f2196f76d1df6ae709177aa2fdbd6bde63cfd9f46"),
        ("fields", "811c0e1ee59d11dcc2583f7ec1ffbc65cfe407df1a5ac9778f4bffe3f0041e49"),
        ("leaves", "555c3d529971c65ac858ebc48ff5932105b9a89624bae03edcee5761e9f2708f"),
        ("origins", "64eedbe56827d6886671cae0292b0e1542108de470869bf125705c2e550e9938"),
        ("witness", "a0726d054f1c043edb3566467c760f47c1d18d2ccb40e16dc555a8b6f34264ac"),
        ("demand", "7345751374be646349fc6b2f50e4a96465a03f7a54b8f3fa348a3ed91ac6b798"),
    ]:
        files[name] = base / (name + ".tsv")
        require(digest(files[name]) == expected, name)
        if name in ("witness", "demand"):
            require(digest(work / "default" / files[name].name) == expected, "Changed default " + name)
    entries, fields, calls, origins = ({key(r): r for r in rows(files[name])}
                                      for name in ("entries", "fields", "leaves", "origins"))
    require(entries.keys() == fields.keys() == calls.keys() == origins.keys(), "Entry mismatch")
    counts = defaultdict(Counter)
    clusters = defaultdict(Counter)
    modes = ("witness", "demand")
    default = (pairs(files[m]) for m in modes)
    stored = (pairs(work / "stored" / files[m].name) for m in modes)
    for reference, original, usual, demand in zip(*default, *stored, strict=True):
        for ref, old, a, b in zip(reference, original, usual, demand, strict=True):
            require(list(old.values())[:8] == list(a.values())[:8] == list(b.values())[:8], (old, a, b))
            k = key(old)
            g, image, _ = k
            if g == "control":
                require(a == ref and b == old, (a, b, ref, old))
                continue
            q, limit = old["property"], int(old["limit"])
            if a["reason"] not in ("budget", "unsupported"):
                require(a["whole"] == b["whole"] and a["body"] == b["body"] and
                        0 <= int(b["cuts"]) <= int(a["work"]) - int(b["work"]), (a, b))
            if a["result"] != "Unknown":
                require(all(a[x] == b[x] for x in ("result", "matched", "offset")), (a, b))

            whole, local = classify(old, entries, calls)
            event, origin = fields[k], origins[k]
            field = event["op"] in (("Ldfld", "Ldsfld") if q == "read" else ("Stfld", "Stsfld"))
            false = field or old["truth"] == "F"
            require(not false or not (whole or local), (old, event))
            for mode, r in zip(modes, (a, b), strict=True):
                verdict = score(r, whole, local)
                hit = r["result"] == "Refuted"
                if field:
                    require(r["body"] == "Unknown" and (not hit or event["offset"] == r["offset"]), (r, event))
                verified = verdict == "refuted" or hit and field
                c = counts[g, mode, limit, q]
                c["n"] += 1
                c["true"] += whole
                c["proved"] += verdict == "proved"
                c["false"] += false
                c["verified"] += verified
                c["partial"] += verdict == "partial"
                c["useful"] += verified or verdict in ("proved", "partial")
                c["unmatched"] += hit and not verified
                c["raw-" + r["result"]] += 1
                if r["result"] == "Unknown":
                    c["reason-" + r["reason"]] += 1
                if q == "read":
                    c["work"] += min(limit, int(r["work"]) + int(r["extra"]))
                    c["completed"] += r["reason"] not in ("budget", "unsupported")
                    c["budget"] += r["reason"] == "budget"
                    c["unsupported"] += r["reason"] == "unsupported"
                    c["search-limit"] += r["search"] == "Work limit"
                if false and not verified:
                    c["blocked-" + (r["reason"] if r["search"] == "skipped" else r["search"])] += 1
                if false and mode == "demand" and limit == 2000:
                    for axis, value in (("image", image), ("owner", (image, origin["owner"])),
                                        ("attribute", origin["attribute"])):
                        cell = clusters[g, q, axis, value]
                        cell["n"] += 1
                        cell["hits"] += verified
    return counts, clusters


def report(counts, clusters):
    columns = ("n true proved false verified partial useful unmatched raw-Proved raw-Refuted "
               "raw-Unknown work completed budget unsupported search-limit").split()
    print("family mode limit property", *columns)
    for key, c in sorted(counts.items()):
        print(*key, *(c[name] for name in columns))
        if key[1:3] == ("demand", 2000):
            print("reasons", {k: v for k, v in c.items() if k.startswith(("blocked-", "reason-"))})
    for g, q in sorted({(k[0], k[3]) for k in counts}):
        for axis in ("image", "owner", "attribute"):
            cells = {k[3]: c for k, c in clusters.items() if k[:3] == (g, q, axis)}
            if axis == "attribute":
                print(g, q, axis, {v: (c["hits"], c["n"]) for v, c in cells.items()})
            else:
                print(g, q, axis, len(cells), mean(100*c["hits"]/c["n"] for c in cells.values()) if cells else None)


if __name__ == "__main__":
    _, driver, root, base, work = sys.argv
    generate(Path(driver), Path(root), Path(work))
    report(*compare(Path(base), Path(work)))
