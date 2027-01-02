"""python3 -B guard_reference.py DOTNET_ROOT runtime.tsv > guards.tsv

Inspect stored CIL only. Assume valid, bound, initialized direct entry,
including a non-null this for instance methods. The conditional operations
do not establish that an admissible entry or any type instantiation exists.
Array guards refer to zero-based explicit parameters, excluding this.
"""

from collections import Counter
from pathlib import Path
from struct import unpack_from
import sys

from check_netstandard import PE, compressed, digest, rows
from check_storage_runtime import LIMITS, MODES, PIN, reference


def code(pe, rva):
    b, p = pe.b, pe.raw(rva)
    if b[p] & 3 == 2:
        size = b[p] >> 2
        p += 1
    else:
        assert b[p] & 3 == 3
        size = unpack_from("<I", b, p + 4)[0]
        p += 4 * (b[p + 1] >> 4)
    return b[p : p + size]


def first(pe, rid):
    rva, impl, flags, _, sig, _ = pe.row(6, rid)
    if not rva or impl & ~0x348 or flags & 0x2C00:  # Abstract, SpecialName or PInvokeImpl
        return
    instance = not flags & 16
    it = iter(pe.blob(sig))
    header = next(it)
    assert bool(header & 32) == instance
    if header & 16:
        compressed(it)  # Generic parameter count
    argc = compressed(it)
    # The stack stores this, explicit parameter numbers, or a constant marker.
    args = (["this"] if instance else []) + list(range(argc))
    b, pc, stack = code(pe, rva), 0, []
    while pc < len(b):
        op = b[pc]
        pc += 1
        if op == 0:
            continue
        if op == 0x25:
            stack.append(stack[-1])
        elif op == 0x26:
            stack.pop()
        elif 2 <= op <= 5:
            stack.append(args[op - 2])
        elif op == 14:
            stack.append(args[b[pc]])
            pc += 1
        elif op == 0xFE and b[pc] == 9:
            stack.append(args[unpack_from("<H", b, pc + 1)[0]])
            pc += 3
        elif 0x14 <= op <= 0x23:
            size = {31: 1, 32: 4, 33: 8, 34: 4, 35: 8}.get(op, 0)
            zero = op == 0x16 or (op in (31, 32) and not any(b[pc : pc + size]))
            stack.append("i4-zero" if zero else "constant")
            pc += size
        elif op in (0x7B, 0x7D, 0x7E, 0x80):
            write, static = op in (0x7D, 0x80), op in (0x7E, 0x80)
            if write:
                stack.pop()
            if not static and stack.pop() != "this":
                return
            token = unpack_from("<I", b, pc)[0]
            table, index = token >> 24, token & 0xFFFFFF
            assert table in (4, 10) and pe.blob(pe.row(table, index)[2])[0] == 6
            if table == 4:
                attrs = pe.row(4, index)[0]
                assert bool(attrs & 16) == static and not attrs & 64 and not (write and attrs & 32)
            # Keep the raw token. MemberRef is not a resolved FieldDef.
            return write, pc - 1, op, f"{token:08X}", "static" if static else "this", "-", instance
        elif op == 0x8E or 0x90 <= op <= 0x99 or 0x9B <= op <= 0xA1:
            write = op >= 0x9B
            if write:
                stack.pop()
            if op != 0x8E and stack.pop() != "i4-zero":
                return
            parameter = stack.pop()
            if isinstance(parameter, int):
                return write, pc - 1, op, "-", "nonnull" if op == 0x8E else "nonempty", parameter, instance
            return
        else:
            return  # No transfers, branches, address formation or other prefixes.


def derive(root):
    population, _ = reference(root)
    folder = root / "shared/Microsoft.NETCore.App/10.0.16"
    files = [(name, (folder / (name + ".dll")).read_bytes()) for name in population]
    assert digest("".join(f"{digest(b)}  {name}.dll\n" for name, b in files).encode()) == PIN
    hits = {}
    for name, data in files:
        pe = PE(data)
        for token in population[name]:
            fact = first(pe, int(token, 16) & 0xFFFFFF)
            if fact:
                write, offset, op, operand, guard, param, instance = fact
                hits[name, token] = ("write" if write else "read", offset, f"{op:02X}",
                                     operand, guard, param, int(instance))
    return population, hits


def main(root, previous):
    population, hits = derive(root)
    assert digest(previous.read_bytes()) == "6df136ef961318813e3ab2d70bd90dfcc8eb528c3d805422302c3867af1126df"
    order = ((i, t, n, m) for i in population for n in LIMITS for t in population[i] for m in MODES)
    prior = {}
    for r, (i, t, n, m) in zip(rows(previous), order, strict=True):
        assert (r["image"], r["token"], r["limit"], r["mode"]) == (i, t, n, m)
        if (i, t) not in hits:
            continue
        q, pc, _, operand, *_ = hits[i, t]
        assert r[q] != "Proved"
        if r["reason"] == "found":
            assert r["property"] == q and (r["field"] or "-") == operand, r
            assert r["path"].split(",")[-1] == f"{t}:{pc}", r
        if n == "2000" and m == "prepared":
            prior[i, t] = r[q]
    assert prior.keys() == hits.keys()
    print("image\ttoken\tproperty\toffset\topcode\toperand\tguard\tparameter\tinstance\tprevious")
    counts = Counter()
    for k, fact in hits.items():
        print(*k, *fact, prior[k], sep="\t")
        family = "text" if k[0].startswith("System.Text.") else "collections"
        counts[family, fact[0], fact[3][:2], fact[4], prior[k]] += 1
    print("entries", sum(map(len, population.values())), "conditional", len(hits),
          "prior", dict(Counter(prior.values())), file=sys.stderr)
    for k, count in sorted(counts.items()):
        print(*k, count, file=sys.stderr)


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))
