"""Compile a bounded, single-output integer relation to a loop-free C# method."""
from collections import Counter
from functools import reduce
import re

INT_MIN, INT_MAX = -(2**31), 2**31 - 1
BRANCH_LIMIT = 32


def extent(form, ranges):
    low = high = form.get(None, 0)
    for x, coefficient in form.items():
        if x is not None:
            lo, hi = ranges[x]
            low += min(coefficient * lo, coefficient * hi)
            high += max(coefficient * lo, coefficient * hi)
    return low, high


def affine(expr, ranges):
    """Map each variable to its coefficient. None denotes the constant term."""
    if type(expr) is int and INT_MIN <= expr <= INT_MAX:
        return Counter({None: expr})
    if isinstance(expr, str) and expr in ranges:
        return Counter({expr: 1})
    if not (isinstance(expr, list) and len(expr) == 3 and expr[0] in ("Add", "Subtract")):
        raise ValueError(f"unsupported integer expression {expr}")
    op, left, right = expr
    a, b = affine(left, ranges), affine(right, ranges)
    if op == "Add":
        a.update(b)
    else:
        a.subtract(b)
    # Every original subtree must have mathematical integer semantics, even
    # when later simplification would remove an overflowing intermediate sum.
    low, high = extent(a, ranges)
    if low < INT_MIN or high > INT_MAX:
        raise ValueError(f"possible Int32 overflow in {expr}")
    return a


def combine(left, right, either=False):
    size = len(left) + len(right) if either else len(left) * len(right)
    if size > BRANCH_LIMIT:
        raise ValueError("too many branches")
    return left + right if either else [a + b for a in left for b in right]


def branches(rule, output, ranges):
    """Disjunction of conjunctions of k * output <= affine(inputs)."""
    if not isinstance(rule, list) or len(rule) != 3:
        raise ValueError(f"unsupported rule {rule}")
    op, left, right = rule
    if op in ("ConditionalOr", "ConditionalAnd"):
        return combine(branches(left, output, ranges), branches(right, output, ranges),
                       op == "ConditionalOr")

    def bound(lhs, rhs, strict=False):
        form = affine(rhs, ranges)
        form.subtract(affine(lhs, ranges))
        form[None] -= int(strict)
        return -form.pop(output, 0), form

    if op in ("LessThan", "LessThanOrEqual"):
        return [[bound(left, right, op == "LessThan")]]
    if op in ("GreaterThan", "GreaterThanOrEqual"):
        return [[bound(right, left, op == "GreaterThan")]]
    if op == "Equals":
        return [[bound(left, right), bound(right, left)]]
    if op == "NotEquals":
        return [[bound(left, right, True)], [bound(right, left, True)]]
    raise ValueError(f"unsupported comparison {op}")


def project(model, output):
    axes, rules = model.get("axes", {}), model.get("rules", {})
    if "unsupported" in model or output not in axes:
        raise ValueError("missing output or unsupported model")
    ranges = {}
    remaining = rules.copy()
    for x, t in axes.items():
        if t != "int" or not re.fullmatch(r"[A-Z][a-zA-Z0-9_]*", x):
            raise ValueError(f"unsupported axis {x}")
        low = remaining.pop(x + ".min", None)
        high = remaining.pop(x + ".max", None)
        if not (isinstance(low, list) and len(low) == 3 and low[:2] == ["GreaterThanOrEqual", x]
                and isinstance(high, list) and len(high) == 3 and high[:2] == ["LessThanOrEqual", x]
                and type(low[2]) is type(high[2]) is int and INT_MIN <= low[2] <= high[2] <= INT_MAX):
            raise ValueError(f"expected finite Range on {x}")
        ranges[x] = low[2], high[2]

    # Input ranges are guarded once, before evaluating any projected bound.
    result = [[]]
    for rule in remaining.values():
        result = combine(result, branches(rule, output, ranges))
    # Omit an endpoint only when another bound in this branch already
    # implies it throughout the input box (e.g. Y <= X with X <= 100).
    lo, hi = ranges[output]
    for branch in result:
        for direction, endpoint in [(-1, -lo), (1, hi)]:
            if not any(k == direction and extent(rhs, ranges)[1] <= endpoint for k, rhs in branch):
                branch.append((direction, {None: endpoint}))
    return ranges, result


def render(form, sign=1):
    # Guard even intermediate terms of our regrouped expression. Original
    # expressions were checked separately for Int32 overflow by affine().
    if sum(abs(v) * (1 if x is None else 2**31) for x, v in form.items()) >= 2**63:
        raise ValueError("projected expression may overflow Int64")
    terms = [(x, v * sign) for x, v in form.items() if x is not None and v]
    terms.sort(key=lambda t: t[1] < 0)
    if form.get(None):
        terms.append((None, form[None] * sign))
    text = ""
    for x, v in terms:
        text += (" - " if v < 0 else " + ") if text else ("-" if v < 0 else "")
        if x is None:
            text += f"{abs(v)}L"
        elif abs(v) == 1:
            text += f"(long){x}"
        else:
            text += f"{abs(v)}L * {x}"
    return text or "0L"


def extreme(bounds, op):
    return reduce(lambda a, b: f"global::System.Math.{op}({a}, {b})", dict.fromkeys(bounds))


def emit(model, output, mode, name):
    if mode not in ("min", "max", "any") or not re.fullmatch(r"[A-Z][a-zA-Z0-9_]*", name):
        raise ValueError("expected any/min/max and PascalCase method")
    ranges, alternatives = project(model, output)
    inputs = [x for x in ranges if x != output]
    parameters = ", ".join("int " + x for x in inputs)
    code = [f"public static int? {name}({parameters})", "{"]
    for x in inputs:
        lo, hi = ranges[x]
        code.append(f"    if ({x} < {lo} || {x} > {hi}) return null;")
    if any(abs(k) > 1 for branch in alternatives for k, _ in branch):
        code.append("    static long floor(long n, long d) => n / d - (n % d < 0 ? 1 : 0);")
    multi = len(alternatives) > 1
    if multi and mode != "any":
        code.append("    int? best = null;")
    for i, branch in enumerate(alternatives):
        guards, lower, upper = [], [], []
        for k, form in branch:
            if not k:
                guards.append(f"0L <= {render(form)}")
                continue
            if abs(k) == 1:
                value = render(form, k)
            else:
                value = f"floor({render(form)}, {abs(k)}L)"
                if k < 0:
                    value = "-" + value
            (lower if k < 0 else upper).append(value)
        suffix = str(i) if multi else ""
        lo, hi = "lo" + suffix, "hi" + suffix
        code.extend([f"    long {lo} = {extreme(lower, 'Max')};",
                     f"    long {hi} = {extreme(upper, 'Min')};"])
        guards.append(f"{lo} <= {hi}")
        pick, cmp = (hi, ">") if mode == "max" else (lo, "<")
        if multi and mode == "any":
            code.append(f"    if ({' && '.join(guards)}) return (int){lo};")
        elif multi:
            guards.append(f"(!best.HasValue || {pick} {cmp} best.Value)")
            code.append(f"    if ({' && '.join(guards)}) best = (int){pick};")
        else:
            code.append(f"    return {' && '.join(guards)} ? (int){pick} : null;")
    if multi:
        code.append("    return null;" if mode == "any" else "    return best;")
    return "\n".join(code + ["}"])


def emit_pair(model, primary, dependent, mode, name):
    """Eliminate a second output via its defining equality. Keep its Range in the projection."""
    if dependent == primary or dependent not in model.get("axes", {}):
        raise ValueError("expected two distinct outputs")
    inputs = [x for x in model["axes"] if x not in (primary, dependent)]
    ranges, _ = project(model, primary)
    choices = [term for term in model["rules"].values()
               if term[:2] == ["Equals", dependent]]
    if len(choices) != 1:
        raise ValueError("need one explicit definition of the second output")
    definition = choices[0][2]
    # Exclude circular definitions and prove no overflow before substitution.
    form = affine(definition, {k: v for k, v in ranges.items() if k != dependent})

    def substitute(expr):
        if expr == dependent:
            return definition
        if isinstance(expr, list):
            return [expr[0], *(substitute(x) for x in expr[1:])]
        return expr

    reduced = {"axes": {k: v for k, v in model["axes"].items() if k != dependent},
               "rules": {key: substitute(term) for key, term in model["rules"].items()
                         if term is not choices[0]}}
    helper = emit(reduced, primary, mode, name + "Value")
    parameters = ", ".join("int " + x for x in inputs)
    return helper + f"""

public static (int {primary}, int {dependent})? {name}({parameters})
{{
    if ({name}Value({", ".join(inputs)}) is not int {primary}) return null;
    return ({primary}, (int)({render(form)}));
}}"""
