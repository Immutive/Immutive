"""python3 -B transfer_origins.py DOTNET_ROOT demand.tsv > transfer_origins.tsv

Read the pinned stored CIL, never load it. Classify only the origin of an
operand's declaring type. In particular, TypeRef may refer into this image.
Neither origin, a MethodDef nor a specific opcode proves dispatch or effects.
Counts under different dimensions overlap. A question contributes once per
dimension except site-path, which counts each question containing that path
once, and only its matching sites. Single-site and single-operand refer to
the entire question. Positions use image, calling body and offset.
"""
from collections import defaultdict
from pathlib import Path
from struct import unpack_from
import csv
import sys

from check_netstandard import PE, compressed, digest, rows
from check_storage_runtime import PIN


def images(root):
    folder = root / "shared/Microsoft.NETCore.App/10.0.16"
    files = sorted((f.name, f.read_bytes()) for f in folder.glob("*.dll")
                   if f.name == "System.Collections.dll" or f.name.startswith(("System.Collections.", "System.Text.")))
    assert len(files) == 11 and digest("".join(f"{digest(b)}  {n}\n" for n, b in files).encode()) == PIN
    return {n[:-4]: PE(b) for n, b in files}


def origin(pe, operand):
    # MethodSpec.Method is MethodDefOrRef. The instantiation arguments
    # do not determine the parent of that definition or reference.
    table, rid = operand >> 24, operand & 0xFFFFFF
    assert table in (10, 43)
    via = "MemberRef"
    if table == 43:
        method = pe.row(43, rid)[0]
        rid = method >> 1
        if not method & 1:
            pe.row(6, rid)
            return "MethodSpec/MethodDef", "MethodDef"
        via = "MethodSpec/MemberRef"
    ref = pe.row(10, rid)[0]
    tag, rid = ref & 7, ref >> 3  # MemberRefParent
    if tag == 4:
        blob = pe.blob(pe.row(27, rid)[0])
        if blob[0] != 0x15:
            return via + f"/TypeSpec/{blob[0]:02X}", "Other"
        assert blob[1] in (0x11, 0x12)
        head = compressed(iter(blob[2:]))  # GENERICINST, TypeDefOrRef
        if head & 3 not in (0, 1):
            return via + "/TypeSpec/GenericInst/Other", "Other"
        tag, rid = head & 3, head >> 2
        via += "/TypeSpec/GenericInst"
    if tag in (0, 1):
        pe.row(2 - tag, rid)
        kind = "TypeRef" if tag else "TypeDef"
        return via + "/" + kind, kind
    return via + "/" + {2: "ModuleRef", 3: "MethodDef"}[tag], "Other"


def check_site(pe, method, offset, operand):
    start = pe.raw(pe.row(6, method & 0xFFFFFF)[0])
    assert method >> 24 == 6
    b = pe.b
    if b[start] & 3 == 2:
        length = b[start] >> 2
        start += 1
    else:
        assert b[start] & 3 == 3
        length = unpack_from("<I", b, start + 4)[0]
        start += 4 * (b[start + 1] >> 4)
    assert 0 <= offset <= length - 5
    pos = start + offset
    assert b[pos] in (0x28, 0x6F, 0x73) and unpack_from("<I", b, pos + 1)[0] == operand


def profile(sites):
    kinds = {v[2] for v in sites}
    yield "conditional", "+".join(sorted(kinds))
    if kinds != {"ExternalCall"}:
        return
    yield "external-only", "all"
    origins = {v[4] for v in sites}
    yield "origin", "+".join(sorted(origins))
    if origins <= {"MethodDef", "TypeDef"}:
        yield "bound", "definition-only"
    elif origins == {"TypeRef"}:
        yield "bound", "reference-only"
    else:
        yield "bound", "mixed" if "Other" not in origins else "other"
    yield "path", "+".join(sorted({v[3] for v in sites}))
    yield "token", "+".join(sorted({"MethodSpec" if v[1][1] >> 24 == 43 else "MemberRef" for v in sites}))


def main(root, path):
    assert digest(path.read_bytes()) == "cd51da1e53f85f9a3ab83ba70bdb6edc9a64a04500a5f1bf3961f1411730111c"
    data = images(root)
    expected = ((i, f"{0x06000000+t:08X}") for i, pe in data.items() for t in range(1, pe.n[6]+1)
                if pe.row(6, t)[0] and not pe.row(6, t)[2] & 0x800)
    selected = (r for r in rows(path) if r["mode"] == "full" and r["limit"] == "2000")
    summary = defaultdict(list)
    for r, (image, token) in zip(selected, expected, strict=True):
        assert (r["image"], r["token"]) == (image, token)
        props = [q for q in ("read", "write") if r[q] == "Unknown" and r["conditional" + q.title()] == "Proved"]
        if not props:
            continue
        assert r["gaps"] and not r["failed"]
        sites = []
        for item in r["gaps"].split(","):
            caller, offset, kind, operand = item.split(":")
            method, pc, op = int(caller, 16), int(offset), int(operand, 16)
            trace = ("-", "-")
            if kind == "ExternalCall":
                check_site(data[image], method, pc, op)
                trace = origin(data[image], op)
            sites.append(((image, method, pc), (image, op), kind, *trace))
        assert len({s[0] for s in sites}) == len(sites)
        family = "text" if image.startswith("System.Text.") else "collections"
        for prop in props:
            if all(site[2] == "ExternalCall" for site in sites):
                for trace in {site[3] for site in sites}:
                    summary["all", prop, "site-path", trace].append(sites)
            for scope in (image, family, "all"):
                for dimension, group in profile(sites):
                    if scope in (image, family) and dimension in ("path", "token"):
                        continue
                    summary[scope, prop, dimension, group].append(sites)
    out = csv.writer(sys.stdout, delimiter="\t", lineterminator="\n")
    out.writerow("scope property dimension group questions one-site one-operand occurrences distinct-sites distinct-operands".split())
    for k, sets in sorted(summary.items()):
        selected_sites = [s for sites in sets for s in sites if k[2] != "site-path" or s[3] == k[3]]
        positions = {s[0] for s in selected_sites}
        operands = {s[1] for s in selected_sites}
        out.writerow([*k, len(sets), sum(len(v)==1 for v in sets), sum(len({s[1] for s in v})==1 for v in sets),
                      len(selected_sites), len(positions), len(operands)])


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))
