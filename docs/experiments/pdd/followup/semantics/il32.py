"""Translate a closed set of straight-line .NET Int32 instructions, including first failure."""
import z3 as z

OVERFLOW, DIV_ZERO = 1, 2
ARGS = z.BitVecs("total held ask left", 32)


class Unsupported(Exception):
    pass


def project(method, diagnostic):
    if method["initializer"]:
        raise Unsupported("type initializer")
    if diagnostic not in (None, "PURE002"):
        raise Unsupported(diagnostic)
    raw = bytes.fromhex(method["il"])
    error = z.IntVal(0)
    stack = []
    pc = 0

    def take():
        nonlocal pc
        if pc == len(raw):
            raise Unsupported("truncated")
        v = raw[pc]
        pc += 1
        return v

    def bit(b):
        return z.If(b, z.BitVecVal(1, 32), z.BitVecVal(0, 32))

    while pc < len(raw):
        op = take()
        if op == 0xFE:
            op = 0xFE00 | take()
        if 0x02 <= op <= 0x05 and op - 2 < method["arity"]:  # ldarg.n
            stack.append(ARGS[op - 2])
        elif op == 0x16:  # ldc.i4.0
            stack.append(z.BitVecVal(0, 32))
        elif op == 0x1F:  # ldc.i4.s
            n = take()
            stack.append(z.BitVecVal(n if n < 128 else n - 256, 32))
        elif op == 0x2A and pc == len(raw) and len(stack) == 1:
            value = stack.pop()
            return (value != 0 if method["logical"] else value), error
        elif op in (0x58, 0x59, 0x5B, 0x5F, 0x60, 0xD6, 0xFE01, 0xFE02, 0xFE04) and len(stack) >= 2:
            y, x = stack.pop(), stack.pop()
            if op in (0x58, 0xD6):
                result = x + y
                if op == 0xD6:  # add.ovf
                    bad = z.SignExt(1, x) + z.SignExt(1, y) != z.SignExt(1, result)
                    error = z.If(z.And(error == 0, bad), OVERFLOW, error)
            elif op == 0x59:
                result = x - y
            elif op == 0x5B:  # div, truncation toward zero
                bad = z.And(x == -(2**31), y == -1)
                new = z.If(y == 0, DIV_ZERO, z.If(bad, OVERFLOW, 0))
                error = z.If(error == 0, new, error)
                result = x / y
            elif op == 0x5F:
                result = x & y
            elif op == 0x60:
                result = x | y
            else:
                result = bit({0xFE01: x == y, 0xFE02: x > y, 0xFE04: x < y}[op])
            stack.append(result)
        else:
            raise Unsupported(f"unsupported IL/stack 0x{op:02X}")
    raise Unsupported("no return")
