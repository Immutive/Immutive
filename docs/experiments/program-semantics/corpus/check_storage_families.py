"""Recheck the frozen two-family replication. The rejected images still count."""
from collections import defaultdict
from pathlib import Path
import sys

from check_calibration import require
from check_storage_holdout import collect, report
from check_storage_leaves import key, rows
from check_storage_origins import index, report as concentration

families = {"http": (7, 2263), "vstest": (10, 2471)}
fixed = {
    "entries": "2c155335bf92ddf400a8682f2196f76d1df6ae709177aa2fdbd6bde63cfd9f46",
    "fields": "811c0e1ee59d11dcc2583f7ec1ffbc65cfe407df1a5ac9778f4bffe3f0041e49",
    "leaves": "555c3d529971c65ac858ebc48ff5932105b9a89624bae03edcee5761e9f2708f",
    "origins": "64eedbe56827d6886671cae0292b0e1542108de470869bf125705c2e550e9938",
    "witness": "a0726d054f1c043edb3566467c760f47c1d18d2ccb40e16dc555a8b6f34264ac",
    "demand": "7345751374be646349fc6b2f50e4a96465a03f7a54b8f3fa348a3ed91ac6b798",
}


def study(root):
    counts = collect(root, expected=fixed, groups=families, images=17, entries_count=4734)
    origins, fields = (index(root / (name + ".tsv")) for name in ("origins", "fields"))
    require(origins.keys() == fields.keys(), "Different metadata")
    for mode in ("witness", "demand"):
        seen = set()
        for r in rows(root / (mode + ".tsv")):
            if r["group"] == "control":
                continue
            k = key(r), r["property"], r["limit"]
            require(key(r) in origins and k not in seen, k)
            seen.add(k)
            require((r["result"], r["reason"], r["work"], r["search"]) ==
                    ("Unknown", "unsupported", "1", "skipped"), r)
        require(len(seen) == 4 * len(origins), mode)
    data = defaultdict(list)
    for r in rows(root / "demand.tsv"):
        if r["group"] == "control" or r["limit"] != "2000":
            continue
        k, q = key(r), r["property"]
        o, f = origins[k], fields[k]
        field = f["op"] in (("Ldfld", "Ldsfld") if q == "read" else ("Stfld", "Stsfld"))
        if field or r["truth"] == "F":
            data[k[0], q].append(dict(image=k[1], owner=(k[1], o["owner"]), field=(k[1], f["field"]),
                                      attribute=o["attribute"], old=False, new=False,
                                      search=r["reason"], input=None))
    for g, (n, size) in families.items():
        images = {i for group, i, _ in origins if group == g}
        require(len(images) == n and sum(k[0] == g for k in origins) == size, g)
        print("family", g)
        report({k: v for k, v in counts.items() if k[1] in images}, size)
        for q in ("read", "write"):
            for mark in ("all", "present", "absent", "unknown"):
                selected = [r for r in data[g, q] if mark == "all" or r["attribute"] == mark]
                concentration(g, q, mark, selected)


if __name__ == "__main__":
    root = Path(sys.argv[1])
    for mode in ("witness", "demand"):
        name = mode + ".tsv"
        require((root / "before" / name).read_bytes() == (root / "after" / name).read_bytes(), name)
    study(root / "before")
