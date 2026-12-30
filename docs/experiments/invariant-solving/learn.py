"""Synthesize a guarded C# expression from a complete, finite table of observations."""
import operator
import re


def _identifier(name):
    if not isinstance(name, str) or not re.fullmatch(r"[A-Za-z_][A-Za-z_0-9]*", name):
        raise ValueError("expected an ASCII identifier")
    # A verbatim identifier also works for C# keywords.
    return name if name[0].isupper() else "@" + name


def _int32(value):
    return type(value) is int and -(2**31) <= value < 2**31


def _fit(rows, a, b):
    # The first non-null observation determines the only possible constant.
    constant = next((v for v in rows.values() if v is not None), None)
    if constant is None:
        return None, "null"

    comparisons = (("<", operator.lt), (">", operator.gt), ("<=", operator.le),
                   (">=", operator.ge), ("==", operator.eq), ("!=", operator.ne))
    guards = [(None, lambda x, y: False)]
    guards.extend((f"{a} {op} {b}", test) for op, test in comparisons)
    terms = ((str(constant), lambda x, y: constant),
             (a, lambda x, y: x), (b, lambda x, y: y),
             (f"global::System.Math.Min({a}, {b})", min),
             (f"global::System.Math.Max({a}, {b})", max),
             (f"{a} + {b}", operator.add),
             (f"{a} - {b}", operator.sub),
             (f"{b} - {a}", lambda x, y: y - x))
    for guard, reject in guards:
        if any(reject(*p) != (v is None) for p, v in rows.items()):
            continue
        for expression, compute in terms:
            # Each term uses at most one operation. Matching an int32 on every
            # reachable row also rules out C# intermediate overflow.
            if all((None if reject(*p) else compute(*p)) == v for p, v in rows.items()):
                return guard, expression
    raise ValueError("no expression in the grammar matches the complete table")


def emit(rows: dict[tuple[int, int], int | None], inputs: tuple[str, str], name: str) -> str:
    """Reject incomplete rectangles. The generated method returns null outside the table."""
    if len(inputs) != 2 or inputs[0] == inputs[1]:
        raise ValueError("expected two distinct inputs")
    a, b = map(_identifier, inputs)
    if not rows or any(not isinstance(p, tuple) or len(p) != 2 or not all(map(_int32, p))
                       or (v is not None and not _int32(v)) for p, v in rows.items()):
        raise ValueError("expected a nonempty table of int32 pairs and nullable int32 results")
    xs, ys = zip(*rows)
    x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
    if len(rows) != (x1 - x0 + 1) * (y1 - y0 + 1):
        raise ValueError("missing observations inside the input rectangle")

    guard, expression = _fit(rows, a, b)
    lines = [f"public static int? {_identifier(name)}(int {a}, int {b})", "{"]
    if expression != "null":
        bounds = f"{a} < {x0} || {a} > {x1} || {b} < {y0} || {b} > {y1}"
        lines.append(f"    if ({bounds}) return null;")
    if guard:
        lines.append(f"    if ({guard}) return null;")
    lines.extend([f"    return {expression};", "}"])
    return "\n".join(lines)
