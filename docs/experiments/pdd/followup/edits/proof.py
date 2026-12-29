"""Z3 model of two writes, row validation reuse, and two deliberately unsafe shortcuts."""
import z3 as z


def expect(name, formula, expected, witness=()):
    solver = z.Solver()
    solver.set(timeout=5000)
    solver.add(formula)
    result = solver.check()
    if result != expected:
        detail = solver.reason_unknown() if result == z.unknown else str(result)
        raise RuntimeError(f"{name} {detail}")
    print(name, result, *(f"{v}={solver.model().eval(v)}" for v in witness))


print("Z3", z.get_version_string())
# Keys are equivalence-class identifiers. An extra bit distinguishes absent from zero.
k, a, b, u, v, previous = z.BitVecs("k a b u v previous", 32)
missing = z.BitVecVal(0, 33)
prior = z.If(z.Bool("exists"), z.Concat(z.BitVecVal(1, 1), previous), missing)


def put(key, amount, old):
    return z.If(k == key, z.Concat(z.BitVecVal(1, 1), amount), old)


ab = put(b, v, put(a, u, prior))
ba = put(a, u, put(b, v, prior))
expect("distinct-or-equal-write", z.And(z.Or(a != b, u == v), ab != ba), z.unsat)
expect("same-key-overwrite", z.And(a == b, k == a, u != v, ab == ba), z.unsat)
# Concrete equality classes BASE=base and SHIP=ship in the C# test.
expect("drop-alias-check", z.And(a == 0, b == 0, k == a, u == 1, v == 2, ab != ba),
       z.sat, [a, b, k, u, v])

# Signed comparisons, same rule and stable row key. 'dirty' covers every relevant input.
close, end, close2, end2 = z.BitVecs("close end close2 end2", 32)
exists = z.Bool("present_in_previous_version")
dirty = z.Or(z.Not(exists), close != close2, end != end2)
expect("reuse-by-input", z.If(dirty, end2 > close2, end > close) != (end2 > close2), z.unsat)
expect("omit-parent", z.And(exists, end == 35, end2 == end, close == 35, close2 == 32,
                            (end > close) != (end2 > close2)), z.sat, [close, close2, end])

# The two keys keep their positions. Sum in 33 bits is exact for two signed 32-bit values.
x, y, p, q = z.BitVecs("x y p q", 32)
def summary(i, j):
    return z.SignExt(1, i) + z.SignExt(1, j), z.If(i > j, i, j)


s, m = summary(x, y)
t, n = summary(p, q)
expect("same-summary-different-target", z.And(
    close == 32, x == 32, y == 35, p == 35, q == 32, s == t, m == n,
    (x > close) != (p > close)), z.sat, [x, y, p, q, close])
