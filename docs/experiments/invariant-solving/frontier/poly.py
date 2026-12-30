"""Translate the bounded integer fragment of the #455 Roslyn IR to isl sets."""
import re

import islpy as isl

PARAM, SET = isl.dim_type.param, isl.dim_type.set
I32 = -(2**31), 2**31 - 1
OPS = {"Equals": "=", "NotEquals": "!=", "GreaterThan": ">", "LessThan": "<",
       "GreaterThanOrEqual": ">=", "LessThanOrEqual": "<="}


def ranges(model):
    if "unsupported" in model:
        raise ValueError(model["unsupported"])
    result = {}
    for name, kind in model["axes"].items():
        if kind != "int" or not re.fullmatch("[A-Z][a-zA-Z0-9_]*", name):
            raise ValueError(f"unsupported field {name}")
        lo, hi = (model["rules"].get(name + k, []) for k in (".min", ".max"))
        if (len(lo) != 3 or len(hi) != 3 or lo[:2] != ["GreaterThanOrEqual", name]
                or hi[:2] != ["LessThanOrEqual", name] or type(lo[2]) is not int
                or type(hi[2]) is not int or not I32[0] <= lo[2] <= hi[2] <= I32[1]):
            raise ValueError(f"missing or invalid Range on {name}")
        result[name] = lo[2], hi[2]
    return result


def term(expr, spans):
    """Compute conservative bounds at *every* node, before any cancellation."""
    if isinstance(expr, str) and expr in spans:
        return expr, *spans[expr]
    if type(expr) is int and I32[0] <= expr <= I32[1]:
        return str(expr), expr, expr
    if not isinstance(expr, list) or len(expr) != 3:
        raise ValueError(f"not an integer expression: {expr}")
    op, x, y = expr
    a, al, ah = term(x, spans)
    b, bl, bh = term(y, spans)
    if op == "Add":
        s, lo, hi = f"({a} + {b})", al + bl, ah + bh
    elif op == "Subtract":
        s, lo, hi = f"({a} - {b})", al - bh, ah - bl
    elif op == "Multiply" and (type(x) is int or type(y) is int):
        if type(y) is int:
            a, b = b, a
        ends = (al * bl, al * bh, ah * bl, ah * bh)
        s, lo, hi = f"({a} * {b})", min(ends), max(ends)
    else:
        raise ValueError(f"non-affine expression: {expr}")
    if lo < I32[0] or hi > I32[1]:
        raise ValueError(f"possible Int32 overflow: {expr}")
    return s, lo, hi


def condition(expr, spans):
    if type(expr) is bool:
        return "1 = 1" if expr else "1 = 0"
    op, *args = expr
    if op == "Not":
        return f"not ({condition(args[0], spans)})"
    a, b = args
    if op in ("ConditionalAnd", "ConditionalOr"):
        join = "and" if op == "ConditionalAnd" else "or"
        return f"({condition(a, spans)} {join} {condition(b, spans)})"
    if op not in OPS:
        raise ValueError(f"unsupported comparison: {op}")
    return f"({term(a, spans)[0]} {OPS[op]} {term(b, spans)[0]})"


def relation(model, outputs):
    spans = ranges(model)
    if len(set(outputs)) != len(outputs) or not set(outputs) <= spans.keys():
        raise ValueError("unknown or repeated output")
    inputs = [k for k in spans if k not in outputs]
    rules = " and ".join(condition(r, spans) for r in model["rules"].values()) or "1 = 1"
    return isl.Set(f"[{','.join(inputs)}] -> {{ [{','.join(outputs)}] : {rules} }}")
