"""python3 -B expected_receivers.py SDK_DIR BASELINE_DIR OLD_TRACE > receivers.tsv

Positive checks on the 43 images of expected_calls.py. Assume valid, bound
and initialized direct entry. Only stored CIL counts for HTTP and VSTest.
No dispatch or normal return is inferred. The old answers select questions
after the witnesses have been derived. A call of -1 means the entry itself.
"""

from bisect import bisect_right
from collections import defaultdict
from pathlib import Path
from struct import unpack_from
import sys

from check_netstandard import digest, key, rows, signature
from expected_calls import byref_types, images, receiver


def choices(pe, generics, byref):
    # Keys and candidates are TypeDef row numbers. Collect every concrete,
    # valid descendant in metadata order, including indirect descendants.
    derived = defaultdict(list)
    for rid in range(1, pe.n[2] + 1):
        if not receiver(pe, rid, generics, byref):
            continue
        base = pe.row(2, rid)[3]
        while base and base % 4 == 0:
            owner = base // 4
            flags, _, _, base, *_ = pe.row(2, owner)
            if flags & 0x80:
                derived[owner].append(rid)
    return derived


def cell(pe, owner, generics, byref):
    flags, _, _, base, *_ = pe.row(2, owner)
    if flags & 0x10B0 or not flags & 0x100 or 2 * owner in generics or owner in byref or base % 4 != 1:
        return False
    scope, name, ns = pe.row(1, base // 4)
    if scope % 4 != 2 or (pe.text(ns), pe.text(name)) != ("System", "ValueType"):
        return False
    ref = pe.row(35, scope // 4)
    return not ref[4] and not ref[7] and (pe.text(ref[6]), ref[:4], pe.blob(ref[5]).hex()) in (
        ("mscorlib", (4, 0, 0, 0), "b77a5c561934e089"),
        ("netstandard", (2, 0, 0, 0), "cc7b13ffcd2ddd51"),
    )


def prefix(pe, rid, generics, outer=None):
    rva, impl, flags, _, sig, _ = pe.row(6, rid)
    if not rva or impl & ~0x348 or flags & 0x2400 or 2 * rid + 1 in generics:
        return
    instance = not flags & 16
    if flags & (0x800 if outer is None else 0x1000) or (outer is None and not instance):
        return
    try:
        count, _ = signature(pe, pe.blob(sig), instance)
    except ValueError:
        return
    # Each bit denotes identity with this, never truthiness. A static child
    # may be passed the entry receiver as an explicit argument.
    slots = count + instance
    if outer is None:
        args = [True] + [False] * count
    else:
        assert slots <= len(outer)
        args = outer[len(outer) - slots:]
        if instance and not args[0]:
            return
    start = pe.raw(rva)
    b = pe.b
    if b[start] & 3 == 2:
        size = b[start] >> 2
        start += 1
    else:
        assert b[start] & 3 == 3
        size = unpack_from("<I", b, start + 4)[0]
        start += 4 * (b[start + 1] >> 4)
    # Handlers need no edges here. The only instructions preceding the
    # call or the first field are argument loads and nonthrowing constants.
    code = b[start : start + size]
    stack = []
    pos = 0
    while True:
        op = code[pos]
        if 2 <= op <= 5 or op == 14:
            stack.append(args[code[pos + 1] if op == 14 else op - 2])
            pos += 1 + (op == 14)
        elif 0x14 <= op <= 0x20:  # ldnull or ldc.i4
            stack.append(False)
            pos += 1 + {0x1F: 1, 0x20: 4}.get(op, 0)
        elif op in (0x28, 0x7B, 0x7D, 0x7E, 0x80):
            return pos, op, unpack_from("<I", code, pos + 1)[0], stack
        else:
            return


def witnesses(pe):
    generics = {pe.row(42, i)[2] for i in range(1, pe.n[42] + 1)}
    byref = set(byref_types(pe))
    options = choices(pe, generics, byref)
    fields = [pe.row(2, i)[4] for i in range(1, pe.n[2] + 1)]
    for owner in range(1, pe.n[2] + 1):
        if owner in options:
            kind, candidates = "ExactObject", options[owner]
        elif cell(pe, owner, generics, byref):
            kind, candidates = "LocalAddress", [owner]
        else:
            continue
        end = pe.starts[owner] if owner < len(pe.starts) else pe.n[6] + 1
        for rid in range(pe.starts[owner - 1], end):
            event = prefix(pe, rid, generics)
            if not event:
                continue
            call, target = -1, 0x06000000 + rid
            if event[1] == 0x28:  # call names the exact body, even for a virtual declaration.
                call, _, target, stack = event
                child = target & 0xFFFFFF
                if target >> 24 != 6 or bisect_right(pe.starts, child) != owner:
                    continue
                event = prefix(pe, child, generics, stack)
                if not event:
                    continue
            offset, op, token, stack = event
            index = token & 0xFFFFFF
            if token >> 24 != 4 or bisect_right(fields, index) != owner:
                continue
            write, shared = op in (0x7D, 0x80), op in (0x7E, 0x80)
            flags = pe.row(4, index)[0]
            if flags & 64 or bool(flags & 16) != shared or (write and flags & 32):
                continue
            if write:
                stack.pop()
            if not shared and not stack.pop():
                continue
            yield (f"{0x06000000 + rid:08X}", "write" if write else "read", kind, f"{0x02000000 + owner:08X}",
                   f"{0x02000000 + candidates[0]:08X}", len(candidates), call, f"{target:08X}", offset, f"{token:08X}")


def main(sdk, baseline, trace):
    found = {}
    for group, image, pe in images(sdk):
        for token, prop, *site in witnesses(pe):
            found[group, image, token, prop] = site
    assert digest(trace.read_bytes()) == "4b682ea0fc268c9d96216e4ea05d835848f468541fd36cd957edf0c1455fb56e"
    old = {key(r): r["reason"] for r in rows(trace) if r["limit"] == "2000"}
    result = []
    for folder, pin in (
        ("known", "7d5699607b3e113312b8b426f36ac39613fe127592cfdd6eff098047e5f18f8c"),
        ("extra", "bdce57a8fdd77c5afffa9d058b5d7517d67bf62713203df9bd29ce8a3e4522d9"),
        ("stored", "c76415d6299f59b67396dbe233d837bbda3b66ef441c9f417097251104d87787"),
    ):
        path = baseline / folder / "demand.tsv"
        assert digest(path.read_bytes()) == pin, path
        for r in rows(path):
            k = (*key(r), r["property"])
            if r["limit"] != "2000" or k not in found or int(r["cuts"]) < 0:
                continue
            if r["result"] == r["body"] == "Unknown":
                site = found[k]
                assert r["truth"] == "?" and old[key(r)] == (
                    "Unsupported direct-entry declaring type" if site[0] == "ExactObject"
                    else "Unresolved direct-entry base type"
                ), k
                result.append((*k, *site))
    assert len(result) == 879 and sum(r[4] == "ExactObject" for r in result) == 437
    print("group\timage\ttoken\tproperty\tkind\towner\treceiver\tchoices\tcall\ttarget\toffset\tfield")
    for record in result:
        print(*record, sep="\t")


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))
