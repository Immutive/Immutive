"""python3 -B expected_calls.py SDK_DIR BASELINE_DIR > expected.tsv

Use check_netstandard.py from b3a17050. SDK_DIR ends in sdk/10.0.405.
Read the 43 pinned SDK images as data. Math.NET was emitted in memory.
Assume valid, bound CIL and initialized types at direct entry. Only the
stored CIL is considered for HTTP and VSTest. No normal return is needed.
"""

from bisect import bisect_right
from pathlib import Path
from struct import unpack_from
import sys

from check_netstandard import PE, digest, families, key, rows, signature


def images(sdk):
    tools = sdk / "DotnetTools/dotnet-format"
    fx = sdk / "Sdks/Microsoft.NET.Sdk/tools/net472"
    fixed = [tools / (n + ".dll") for n in ("Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp", "Microsoft.Build")]
    fixed += [fx / (n + ".dll") for n in ("NuGet.Packaging", "NuGet.Protocol", "Newtonsoft.Json")]
    fixed += [sdk / "DotnetTools/dotnet-watch/10.0.405/tools/net10.0/any/Spectre.Console.dll"]
    calibration = [tools / (n + ".dll") for n in ("Humanizer", "System.CommandLine", "Microsoft.Extensions.DependencyInjection")]
    omit = {"Microsoft.DiaSymReader", "Microsoft.Extensions.FileSystemGlobbing", "Microsoft.Extensions.Logging",
            "Microsoft.NET.StringTools"}
    validation = [p for p in tools.glob("*.dll") if p not in calibration and p.stem not in omit
                  and not p.stem.startswith(("Microsoft.CodeAnalysis", "Microsoft.Build"))]
    for group, paths, pin in (
        ("fixed", fixed, "e5d5ae715e84a7859606d5b41eddc52c65452ca33c8a59eca609da3aceeb8a39"),
        ("calibration", calibration, "e54c9e1fe5cbdf934ed4777e00caea24a66a1ecca1ce591ad0c5c9ad99c98070"),
        ("validation", validation, "a9862dcb2f7bf4b09fdbe29642c9d8e224995981a5ba9155bbb072aa25a11959"),
    ):
        files = sorted((p.stem, p.read_bytes()) for p in paths)
        assert digest("".join(f"{digest(b)}  {n}.dll\n" for n, b in files).encode()) == pin, group
        for name, data in files:
            yield group, name, PE(data)
    yield from families(sdk.parent.parent)


def byref_types(pe):
    # CustomAttribute on a TypeDef. Resolve the constructor's owner by table.
    for row in range(1, pe.n[12] + 1):
        parent, ctor, _ = pe.row(12, row)
        if parent % 32 != 3:
            continue
        if ctor % 8 == 2:
            owner = pe.row(2, bisect_right(pe.starts, ctor // 8))
        else:
            ref = pe.row(10, ctor // 8)[0]
            if ref % 8 not in (0, 1):
                continue
            owner = pe.row(2 - ref % 8, ref // 8)
        if pe.text(owner[1]) == "IsByRefLikeAttribute":
            yield parent // 32


def receiver(pe, owner, generics, byref):
    # A non-null exact object or a writable address of a zero-initialized struct.
    if pe.row(2, owner)[0] & 0x80:
        return False
    current = owner
    for _ in range(pe.n[2]):
        flags, _, _, base, *_ = pe.row(2, current)
        if flags & 0x1030 or current * 2 in generics or not base or base % 4 > 1:
            return False
        if base % 4 == 1:
            break
        current = base // 4
    else:
        raise ValueError("Cyclic ancestry")
    scope, name, ns = pe.row(1, base // 4)
    if scope % 4 != 2 or pe.text(ns) != "System":
        return False
    ref = pe.row(35, scope // 4)
    if ref[4] or ref[7]:
        return False
    identity = pe.text(ref[6]), pe.blob(ref[5]).hex()
    core = identity in (("System.Runtime", "b03f5f7f11d50a3a"), ("System.Private.CoreLib", "7cec85d7bea7798e"))
    if pe.text(name) == "ValueType":
        return core and current == owner and bool(flags & 0x100) and owner not in byref
    return pe.text(name) == "Object" and (
        core or (identity == ("mscorlib", "b77a5c561934e089") and ref[:4] == (4, 0, 0, 0))
        or (identity == ("netstandard", "cc7b13ffcd2ddd51") and ref[:4] == (2, 0, 0, 0))
    )


def prefix(pe, rid, generics, callee=False):
    rva, impl, flags, _, sig, _ = pe.row(6, rid)
    # Ordinary managed instance bodies. Allow accessor targets but no constructors or virtual targets.
    if not rva or impl & ~0x348 or flags & 0x2410 or rid * 2 + 1 in generics or flags & (0x1040 if callee else 0x800):
        return
    start = pe.raw(rva)
    b = pe.b
    if b[start] & 3 == 2:
        size = b[start] >> 2
        start += 1
    else:
        assert b[start] & 3 == 3
        if b[start] & 8:  # Extra sections, including exception handlers
            return
        size = unpack_from("<I", b, start + 4)[0]
        start += 4 * (b[start + 1] >> 4)
    code = b[start : start + size]
    pos, args = 0, []
    while code[pos] in (2, 3, 4, 5, 14):  # ldarg.0 .. ldarg.3 and ldarg.s
        short = code[pos] == 14
        args.append(code[pos + 1] if short else code[pos] - 2)
        pos += 1 + short
    if not args or code[pos] not in ((0x7B, 0x7D) if callee else (0x28,)):
        return
    operand = unpack_from("<I", code, pos + 1)[0]
    if operand >> 24 != (4 if callee else 6):
        return
    try:
        count, _ = signature(pe, pe.blob(sig), True)
    except ValueError:
        return
    assert max(args) <= count
    return count, args, pos, operand, code[pos]


def witnesses(pe):
    generics = {pe.row(42, i)[2] for i in range(1, pe.n[42] + 1)}
    byref = set(byref_types(pe))
    fields = [pe.row(2, i)[4] for i in range(1, pe.n[2] + 1)]
    for rid in range(1, pe.n[6] + 1):
        outer = prefix(pe, rid, generics)
        if not outer:
            continue
        _, stack, call, target, _ = outer
        owner = bisect_right(pe.starts, rid)
        child = target & 0xFFFFFF
        if bisect_right(pe.starts, child) != owner or not receiver(pe, owner, generics, byref):
            continue
        inner = prefix(pe, child, generics, callee=True)
        if not inner:
            continue
        count, loads, offset, field, op = inner
        # The call consumes only the top count + 1 values. For stfld the
        # receiver is under the value. Both receivers must be the original this.
        actual = stack[-(count + 1):]
        write = op == 0x7D
        assert len(actual) == count + 1 and len(loads) >= 1 + write
        if actual[0] != 0 or actual[loads[-1 - write]] != 0:
            continue
        index = field & 0xFFFFFF
        flags = pe.row(4, index)[0]
        if bisect_right(fields, index) != owner or flags & 0x50 or (write and flags & 0x20):
            continue
        yield f"{0x06000000 + rid:08X}", "write" if write else "read", call, f"{target:08X}", offset, f"{field:08X}"


def main(sdk, baseline):
    # Derive the actual accesses before consulting any frozen answers.
    found = {}
    for group, image, pe in images(sdk):
        for token, prop, *site in witnesses(pe):
            found[group, image, token, prop] = site
    result = []
    for folder, pin in (
        ("known", "7d5699607b3e113312b8b426f36ac39613fe127592cfdd6eff098047e5f18f8c"),
        ("extra", "bdce57a8fdd77c5afffa9d058b5d7517d67bf62713203df9bd29ce8a3e4522d9"),
        ("stored", "c76415d6299f59b67396dbe233d837bbda3b66ef441c9f417097251104d87787"),
    ):
        path = baseline / folder / "demand.tsv"
        assert digest(path.read_bytes()) == pin, path
        for row in rows(path):
            k = (*key(row), row["property"])
            if row["limit"] == "2000" and k in found:
                assert row["result"] == "Unknown" and row["truth"] == "?" and int(row["cuts"]) >= 0, k
                result.append((*k, *found.pop(k), int(row["body"] == "Unknown")))
    assert not found and len(result) == 1390 and sum(r[-1] for r in result) == 575
    print("group\timage\ttoken\tproperty\tcall\ttarget\toffset\tfield\tno-partial")
    for record in result:
        print(*record, sep="\t")


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))
