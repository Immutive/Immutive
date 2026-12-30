"""Select an iteration strategy by proving local obligations on one row."""

from math import gcd
from textwrap import indent

import islpy as isl

import emit
import loop_check
import poly


def preserved_modulus(model):
    """All nonzero distances must share a divisor. Do not enumerate them."""
    states = poly.relation(model, ["Previous", "Next"])
    states = states.project_out(poly.PARAM, 0, states.dim(poly.PARAM))
    distances = states.apply(isl.Map("{ [p,q] -> [d] : d=q-p or d=p-q }"))
    positive = distances.lower_bound_val(poly.SET, 0, 1)
    if positive.is_empty():
        return 1
    step = positive.dim_min_val(0).to_python()
    while step > 1:
        missed = positive.subtract(isl.Set(f"{{ [d] : d % {step} = 0 }}"))
        if missed.is_empty():
            break
        step = gcd(step, missed.dim_min_val(0).to_python())
    return step if step < 2**31 else 1


def reverse_steps(model, name, modulus=1):
    """Preimage of an arbitrary closed suffix interval, and selection inside it."""
    axes = {k: v for k, v in model["axes"].items() if k != "Next"}
    rules = model["rules"].copy()
    for field in ("TargetMin", "TargetMax"):
        axes[field] = "int"
        for suffix in (".min", ".max"):
            op, _, bound = rules["Next" + suffix]
            rules[field + suffix] = [op, field, bound]
    axes["Next"] = "int"
    # A tuple of internal keys avoids overwriting a user-defined rule.
    rules[("lo",)] = ["LessThanOrEqual", "TargetMin", "Next"]
    rules[("hi",)] = ["LessThanOrEqual", "Next", "TargetMax"]
    constrained = {"axes": axes, "rules": rules}
    pre = poly.relation(constrained, ["Previous", "Next"]).project_out(poly.SET, 1, 1)
    if modulus > 1:
        if "Residue" in axes:
            raise ValueError("reserved residue field")
        pre = pre.add_dims(poly.PARAM, 1).set_dim_name(poly.PARAM, pre.dim(poly.PARAM), "Residue")
        restrict = isl.Set(f"[Residue] -> {{ [p] : p % {modulus} = Residue }}")
        pre = pre.intersect(restrict.align_params(pre.get_space()))
    pick = poly.relation(constrained, ["Next"])
    return [emit.emit(pre, name + "Lower"), emit.emit(pre, name + "Upper", "max"),
            emit.emit(pick, name + "Pick")]


def wrapper(model, name, reverse, modulus=1, *, scalar=False):
    fields = list(model["axes"])[1:-1]
    if len(fields) < 2:
        raise ValueError("loop template requires a tuple of row inputs")
    low, high = poly.ranges(model)["Previous"]
    row = ", ".join("int " + field for field in fields)
    args = ", ".join("jobs[i]." + field for field in fields)
    setup = ""
    pick = f"{name}Step(current, {args})"
    alloc = "var result = new int[jobs.Length];"
    arg = ", residue" if modulus > 1 else ""
    if arg:
        setup = f"int residue = (int)Mod(initial, {modulus}L);\n"
    if scalar:
        # Only required to preserve the exact lower endpoint for solvable
        # sequences. Even for impossible inputs, Pick enforces every transition.
        setup += f"""{alloc}
int lo = {low};
for (int i = jobs.Length - 1; i >= 0; --i)
{{
    result[i] = lo;
    if ({name}Lower({args}, lo, {high}{arg}) is not int left) return null;
    lo = left;
}}
if (initial < lo) return null;
"""
        pick = f"{name}Pick(current, {args}, result[i], {high})"
    elif reverse:
        setup += f"""var targets = new (int Lo, int Hi)[jobs.Length];
int lo = {low}, hi = {high};
for (int i = jobs.Length - 1; i >= 0; --i)
{{
    targets[i] = (lo, hi);
    if ({name}Lower({args}, lo, hi{arg}) is not int left ||
        {name}Upper({args}, lo, hi{arg}) is not int right) return null;
    lo = left;
    hi = right;
}}
if (initial < lo || initial > hi) return null;
// An external initial state can be inside an unreachable hole.
// Always check the first transition with Pick, too.
"""
        pick = f"{name}Pick(current, {args}, targets[i].Lo, targets[i].Hi)"
    if not scalar:
        setup += alloc + "\n"
    return f"""public static int[]? {name}Sequence(int initial, ({row})[] jobs)
{{
    if (initial < {low} || initial > {high}) return null;
{indent(setup, '    ')}    int current = initial;
    for (int i = 0; i < jobs.Length; ++i)
    {{
        if ({pick} is not int next) return null;
        result[i] = current = next;
    }}
    return result;
}}"""


def compile_sequence(model, name, timeout_ms=5000):
    """Return an empty artifact on an inconclusive proof or unsupported template."""
    log = {}
    def finish(strategy, steps, modulus=1):
        # If the extra proof fails the two-bound implementation remains valid.
        check = loop_check.forget_upper(model, steps[0], modulus, timeout_ms=timeout_ms)
        log["forget_upper"] = check
        compact = check["status"] == "verified"
        return strategy, [*steps, wrapper(model, name, True, modulus, scalar=compact)], log

    points = poly.relation(model, ["Next"])
    for order in ("min", "max"):
        step = emit.emit(points, name + "Step", order)
        result = loop_check.forward(model, step, order, timeout_ms=timeout_ms)
        log[order] = result
        if result["status"] == "verified":
            return order, [step, wrapper(model, name, False)], log
        if result.get("stage") != "simulation":
            return "unverified", [], log
    steps = reverse_steps(model, name)
    for strategy in ("interval", "reachable"):
        result = loop_check.reverse(model, *steps, timeout_ms=timeout_ms,
                                    reachable_only=strategy == "reachable")
        log[strategy] = result
        if result["status"] == "verified":
            return finish(strategy, steps)
        if result.get("stage") != "hole":
            return "unverified", [], log
    modulus = preserved_modulus(model)
    if modulus > 1:
        steps = reverse_steps(model, name, modulus)
        result = loop_check.reverse(model, *steps, timeout_ms=timeout_ms, modulus=modulus)
        log["residue"] = dict(result, modulus=modulus)
        if result["status"] == "verified":
            return finish("residue", steps, modulus)
        if result.get("stage") != "hole":
            return "unverified", [], log
    return "unsupported", [], log
