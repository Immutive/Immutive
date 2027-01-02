"""python3 -B declared_reference.py DOTNET_ROOT demand.tsv > declared.tsv

One row per selected entry, in the prior survey order. Read stored CIL and
metadata only. On these trusted, well-formed images a matching declaration
is a candidate. No inference about reachability, effects or runtime binding.
"""

from bisect import bisect_right
from collections import Counter, defaultdict
from pathlib import Path
from struct import unpack_from
import csv
import sys

from check_netstandard import PE, compressed, digest, rows

PIN = "86eeed259ad6945002738a0e84847ac4b3a151411419af8f90a957f08f823f75"


def images(root):
    folder = root / "shared/Microsoft.NETCore.App/10.0.16"
    files = sorted((p.name, p.read_bytes()) for p in folder.glob("*.dll")
                   if p.name == "System.Collections.dll" or p.name.startswith(("System.Collections.", "System.Text.")))
    assert len(files) == 11 and digest("".join(f"{digest(b)}  {n}\n" for n, b in files).encode()) == PIN
    for name, data in files:
        yield name[:-4], PE(data)


def instruction(pe, caller, offset, operand):
    assert caller >> 24 == 6
    start = pe.raw(pe.row(6, caller & 0xFFFFFF)[0])
    b = pe.b
    if b[start] & 3 == 2:
        size = b[start] >> 2
        start += 1
    else:
        assert b[start] & 3 == 3
        size = unpack_from("<I", b, start + 4)[0]
        start += 4 * (b[start + 1] >> 4)
    code = b[start : start + size]
    assert 0 <= offset <= size - 5

    # Walk instruction boundaries from the start, independently of the TSV.
    pos = 0
    while pos < offset:
        op = code[pos]
        pos += 1
        if op == 0xFE:
            ext = code[pos]
            pos += 1
            if ext in (6, 7, 0x15, 0x16, 0x1C):
                pos += 4
            elif 9 <= ext <= 14:
                pos += 2
            elif ext in (0x12, 0x19):
                pos += 1
        elif op == 0x45:
            pos += 4 + 4 * unpack_from("<I", code, pos)[0]
        elif 14 <= op <= 19 or op in (31, 0xDE) or 0x2B <= op <= 0x37:
            pos += 1
        elif op in (33, 35):
            pos += 8
        elif (op in (32, 34, 0x27, 0x28, 0x29, 0x6F, 0x8F, 0xC2, 0xC6, 0xD0, 0xDD)
              or 0x38 <= op <= 0x44 or 0x70 <= op <= 0x75 or op == 0x79 or 0x7B <= op <= 0x81
              or 0x8C <= op <= 0x8D or 0xA3 <= op <= 0xA5):
            pos += 4
    assert pos == offset and code[pos] in (0x28, 0x6F, 0x73)
    assert unpack_from("<I", code, pos + 1)[0] == operand
    return code[pos]


def index(pe):
    arities = Counter(pe.row(42, j)[2] for j in range(1, pe.n[42] + 1))
    definitions = defaultdict(list)
    for rid in range(1, pe.n[6] + 1):
        _, _, _, name, sig, _ = pe.row(6, rid)
        owner = bisect_right(pe.starts, rid)
        definitions[owner, pe.text(name), pe.blob(sig)].append(rid)
    return arities, definitions


def declared(pe, tables, op, operand):
    arities, definitions = tables
    table, rid = operand >> 24, operand & 0xFFFFFF
    assert table in (10, 43)
    method_args = type_args = 0
    if table == 43:
        ref, args = pe.row(43, rid)
        it = iter(pe.blob(args))
        assert next(it) == 0x0A
        method_args = compressed(it)
        assert method_args > 0
        table, rid = (10 if ref & 1 else 6), ref >> 1

    if table == 6:
        origin = "MethodDef"
        owner = bisect_right(pe.starts, rid)
        _, _, _, name, sig, _ = pe.row(6, rid)
    else:
        parent, name, sig = pe.row(10, rid)
        tag, owner = parent & 7, parent >> 3
        if tag == 4:
            # A TypeSpec is useful here only for a constructed named type.
            it = iter(pe.blob(pe.row(27, owner)[0]))
            if next(it) != 0x15 or next(it) not in (0x11, 0x12):
                return "Other", "-", "other"
            head = compressed(it)
            tag, owner = head & 3, head >> 2
            type_args = compressed(it)
            assert type_args > 0
        if tag == 1:
            pe.row(1, owner)
            return "TypeRef", "-", "reference"
        if tag != 0:
            return "Other", "-", "other"
        origin = "TypeDef"
        pe.row(2, owner)
        if arities[owner * 2] != type_args:
            return origin, "-", "type-arity"

    # Compare the exact bytes, without substituting into a generic signature.
    blob = pe.blob(sig)
    found = definitions.get((owner, pe.text(name), blob), [])
    if len(found) != 1:
        return origin, "-", "absent" if not found else "ambiguous"
    candidate = found[0]
    assert table != 6 or candidate == rid
    it = iter(blob)
    declared_args = compressed(it) if next(it) & 16 else 0
    if declared_args != method_args or arities[candidate * 2 + 1] != method_args:
        return origin, "-", "method-arity"
    rva, impl, flags, *_ = pe.row(6, candidate)
    if not rva or flags & 0x2400 or impl & ~0x348:
        return origin, "-", "body"
    if op == 0x6F and flags & 64:
        return origin, "-", "virtual"
    return origin, f"{0x06000000 + candidate:08X}", "candidate"


def main(root, data):
    assert digest(data.read_bytes()) == "cd51da1e53f85f9a3ab83ba70bdb6edc9a64a04500a5f1bf3961f1411730111c"
    full = iter(r for r in rows(data) if r["mode"] == "full" and r["limit"] == "2000")
    out = csv.writer(sys.stdout, delimiter="\t", lineterminator="\n")
    out.writerow("image token caller offset operand origin candidate".split())
    stats = Counter()
    props = Counter()
    for image, pe in images(root):
        tables = index(pe)
        for rid in range(1, pe.n[6] + 1):
            rva, _, flags, *_ = pe.row(6, rid)
            if not rva or flags & 0x800:
                continue
            r = next(full)
            assert (r["image"], r["token"]) == (image, f"{0x06000000 + rid:08X}")
            queries = [q for q in ("read", "write") if r[q] == "Unknown" and r["conditional" + q.title()] == "Proved"]
            if not queries or "," in r["gaps"] or ":ExternalCall:" not in r["gaps"]:
                continue
            caller, pc, kind, operand = r["gaps"].split(":")
            assert kind == "ExternalCall" and not r["failed"]
            op = instruction(pe, int(caller, 16), int(pc), int(operand, 16))
            origin, target, why = declared(pe, tables, op, int(operand, 16))
            out.writerow([image, r["token"], caller, int(pc), operand, origin, target])
            stats[origin, why] += 1
            props.update((q, target != "-") for q in queries)
    assert next(full, None) is None and sum(stats.values()) == 1052
    print("entries", dict(sorted(stats.items())), "questions", dict(sorted(props.items())), file=sys.stderr)


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))
