"""Symbolic checks. No enabled rows or reference edges are inputs to Z3."""

from collections import Counter
import operator

import z3 as z


OPS = {"+": operator.add, "-": operator.sub, "==": operator.eq, "!=": operator.ne,
       "<": operator.lt, ">": operator.gt, "<=": operator.le, ">=": operator.ge,
       "&&": z.And, "||": z.Or, "!": z.Not, "?:": z.If}


def literal(value):
    if type(value) is bool:
        return z.BoolVal(value)
    if type(value) is int:
        return z.BitVecVal(value, 32)
    raise ValueError("unknown literal")


def translate(expr, slots, domains):
    if not isinstance(expr, list):
        return literal(expr)
    op, *args = expr
    if op == "field":
        slot, field = args
        domain = domains[(0, 1, 0, 2, 3)[slot]]
        column = [literal(row["fields"][field]) for row in domain]
        result = column[-1]
        for i in reversed(range(len(column) - 1)):
            result = z.If(slots[slot] == i, column[i], result)
        return result
    return OPS[op](*(translate(arg, slots, domains) for arg in args))


class Unknown(Exception):
    pass


def rows(condition, projection):
    solver = z.Solver()
    solver.set(timeout=5000)
    solver.add(condition)
    found = set()
    while True:
        result = solver.check()
        if result == z.unsat:
            return found
        if result != z.sat:
            raise Unknown(solver.reason_unknown())
        model = solver.model()
        values = tuple(model.eval(x).as_long() for x in projection)
        found.add(values)
        solver.add(z.Or(*(x != i for x, i in zip(projection, values))))


def solve(domains, pre, post):
    # Selectors are mathematical indices. Business values are signed Int32 or bool.
    s, q, n, y, e, m, r, f = z.Ints("s q n y e m r f")
    states, inputs, replies, effects = domains

    def within(x, domain):
        return z.And(0 <= x, x < len(domain))

    def outcome(a, b, c):
        return z.And(within(a, states), within(b, replies), within(c, effects),
                     translate(post, (s, q, a, b, c), domains))

    enabled = z.And(within(s, states), within(q, inputs), translate(pre, (s, q), domains))
    first = outcome(n, y, e)
    both = z.And(enabled, first, outcome(m, r, f))
    return {
        "enabled": rows(enabled, (s, q)),
        "edges": rows(z.And(enabled, first), (s, q, n, y, e)),
        "zero": rows(z.And(enabled, z.Not(z.Exists([n, y, e], first))), (s, q)),
        "many": rows(z.And(both, z.Or(n != m, y != r, e != f)), (s, q)),
        "immediate": rows(z.And(both, z.Or(y != r, e != f)), (s, q)),
    }


def crosscheck(model):
    actual = solve(model["domains"], model["pre"], model["post"])
    enabled = set(map(tuple, model["enabled"]))
    edges = set(map(tuple, model["edges"]))
    counts = Counter(row[:2] for row in edges)
    visible = Counter(row[:2] for row in {edge[:2] + edge[3:] for edge in edges})
    expected = {"enabled": enabled, "edges": edges, "zero": enabled - counts.keys(),
                "many": {p for p in enabled if counts[p] > 1},
                "immediate": {p for p in enabled if visible[p] > 1}}
    for key in expected:
        if actual[key] != expected[key]:
            raise ValueError(f"{model['name']} {key} Z3/C# mismatch {actual[key] ^ expected[key]}")
    return {**model, "enabled": sorted(actual["enabled"]), "edges": sorted(actual["edges"])}
