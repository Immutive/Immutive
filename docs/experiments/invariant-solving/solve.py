"""Solve the restricted Roslyn IR, adapting #54's contracts/check.py.

This consumes the pure expressions extracted from reviewed fixtures. Comparisons
are signed. Unchecked addition and subtraction wrap as in C# Int32.
"""
import operator
from dataclasses import dataclass
from time import monotonic_ns

import z3 as z


@dataclass
class Result:
    status: str
    solutions: list[dict[str, int]]
    reason: str = ""


_OPS = dict(Not=z.Not, ConditionalAnd=z.And, ConditionalOr=z.Or,
            Equals=operator.eq, NotEquals=operator.ne, LessThan=operator.lt,
            LessThanOrEqual=operator.le, GreaterThan=operator.gt,
            GreaterThanOrEqual=operator.ge, Add=operator.add, Subtract=operator.sub)


def _int32(value):
    return type(value) is int and -(1 << 31) <= value < (1 << 31)


def _expression(term, symbols):
    if type(term) is bool:
        return z.BoolVal(term)
    if _int32(term):
        return z.BitVecVal(term, 32)
    if isinstance(term, str):
        return symbols[term]
    if not isinstance(term, list) or not term:
        raise ValueError(f"unsupported term: {term}")
    op, *args = term
    if len(args) != (1 if op == "Not" else 2):
        raise ValueError(f"wrong arity: {op}")
    return _OPS[op](*(_expression(a, symbols) for a in args))


def solve(model, given, *, mode="any", target=None, limit=1, timeout_ms=3000):
    """Fix any subset of fields, returning full assignments in declaration order.

    'sat' means the requested search completed, including exhaustion for 'all'.
    'limit' means another solution exists. On timeout/unknown, enumeration can
    return a partial list. Only 'unsat' certifies an empty set in this IR.
    """
    optimize = mode in ("min", "max")
    if mode not in ("any", "all", "min", "max") or optimize != (target is not None):
        raise ValueError("use any/all without a target or min/max with one")
    if type(limit) is not int or limit <= 0:
        raise ValueError("limit must be a positive integer")
    if type(timeout_ms) is not int or not 0 <= timeout_ms <= 2**31 - 1:
        raise ValueError("invalid timeout")
    if "unsupported" in model:
        return Result("unsupported", [], model["unsupported"])
    axes = model["axes"]
    if not axes or any(t != "int" for t in axes.values()):
        return Result("unsupported", [], "expected Int32 fields")
    if optimize and (not isinstance(target, str) or target not in axes):
        raise ValueError(f"unknown target: {target}")
    if not isinstance(given, dict) or any(k not in axes or not _int32(v) for k, v in given.items()):
        raise ValueError("given must map model fields to Int32 values")

    deadline = monotonic_ns() + timeout_ms * 1_000_000
    symbols = {k: z.BitVec(k, 32) for k in axes}
    solver = z.Optimize() if optimize else z.Solver()
    try:
        for rule in model["rules"].values():
            solver.add(_expression(rule, symbols))
    except (KeyError, TypeError, ValueError, z.Z3Exception) as error:
        return Result("unsupported", [], str(error))
    for name, value in given.items():
        solver.add(symbols[name] == value)
    if optimize:
        # Optimize orders bit vectors as unsigned. Rotate the sign boundary to 0.
        rank = symbols[target] ^ 0x80000000
        objective = (solver.minimize if mode == "min" else solver.maximize)(rank)

    rows = []
    while True:
        # One shared search budget, not one full timeout per witness.
        remaining = (deadline - monotonic_ns() + 999_999) // 1_000_000
        if remaining <= 0:
            return Result("timeout", rows, "search budget exhausted")
        solver.set(timeout=remaining)
        status = solver.check()
        if status == z.unknown:
            reason = solver.reason_unknown()
            return Result("timeout" if "timeout" in reason else "unknown", rows, reason)
        if status == z.unsat:
            return Result("sat" if rows else "unsat", rows)
        if len(rows) == limit:
            return Result("limit", rows, "at least one more solution exists")
        point = solver.model()
        if optimize:
            best = z.IntVal(point.eval(rank, model_completion=True).as_long())
            if not (objective.lower().eq(best) and objective.upper().eq(best)):
                return Result("unknown", [], "optimality not established")
        row = {k: point.eval(x, model_completion=True).as_signed_long()
               for k, x in symbols.items()}
        rows.append(row)
        if mode != "all":
            return Result("sat", rows)
        solver.add(z.Or(*(x != row[k] for k, x in symbols.items())))


def ambiguity(model, inputs, *, timeout_ms=3000):
    """Ask for a single input with two distinct valid outputs, even if no examples were given."""
    if "unsupported" in model:
        return Result("unsupported", [], model["unsupported"])
    axes = model["axes"]
    inputs = set(inputs)
    if not inputs < set(axes):
        raise ValueError("expected a proper subset of fields as inputs")

    # '$' cannot occur in a C# property name, so these copies are disjoint.
    rename = {k: "$" + k for k in axes if k not in inputs}

    def copy(term):
        if isinstance(term, list):
            return [term[0], *(copy(t) for t in term[1:])]
        return rename.get(term, term)

    rules = dict(model["rules"])
    for i, term in enumerate(model["rules"].values()):
        rules[f"$copy{i}"] = copy(term)
    different = None
    for k, other in rename.items():
        neq = ["NotEquals", k, other]
        different = neq if different is None else ["ConditionalOr", different, neq]
    rules["$$distinct"] = different
    both = {"axes": {**axes, **{new: axes[k] for k, new in rename.items()}}, "rules": rules}
    result = solve(both, {}, timeout_ms=timeout_ms)
    if result.status != "sat":
        return result
    pair, = result.solutions
    return Result("sat", [{k: pair[side.get(k, k)] for k in axes} for side in ({}, rename)])
