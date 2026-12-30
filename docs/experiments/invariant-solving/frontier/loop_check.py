"""Check the local obligations for iterating a transition on finite sequences."""
import operator

import z3 as z

from verify import Audit, Parser, guarded, require


def transition(model, timeout_ms):
    audit = Audit(model, timeout_ms)
    fields = list(audit.symbols)
    require(fields[0] == "Previous" and fields[-1] == "Next", "expected Previous, inputs, Next")
    require(not {"TargetMin", "TargetMax"}.intersection(fields), "reserved target field")
    rules = model["rules"]
    for suffix in (".min", ".max"):
        require(rules["Previous" + suffix][2] == rules["Next" + suffix][2],
                "state ranges must coincide")
    return audit, fields[1:-1]


def counterexample(stage, point, fields):
    inputs = {k: point.eval(v, model_completion=True).as_long() for k, v in fields.items()}
    return {"status": "counterexample", "stage": stage, "kind": stage, "inputs": inputs}


@guarded
def forward(model, source, order="min", timeout_ms=5000):
    """An extremal step is safe if a better state can match every worse-state move."""
    require(order in ("min", "max"), "expected min or max")
    audit, inputs = transition(model, timeout_ms)
    check = audit.method(["Previous", *inputs], ["Next"], source, audit.feasible, order)
    if check["status"] != "verified":
        return dict(stage="pick", **check)

    dominates = operator.le if order == "min" else operator.ge
    p1, q1 = audit.symbols["Previous"], audit.symbols["Next"]
    p2, q2 = z.Ints("$p2 $q2")
    move = z.substitute(audit.feasible, (p1, p2), (q1, q2))
    match = audit.exists("Next", z.And(audit.feasible, dominates(q1, q2)))
    point = audit.witness(audit.bounds["Previous"], dominates(p1, p2), move, z.Not(match))
    if point is not None:
        fields = {k: audit.symbols[k] for k in inputs}
        return counterexample("simulation", point, dict(fields, p1=p1, p2=p2, q2=q2))
    return {"status": "verified"}


@guarded
def reverse(model, lower, upper, pick, timeout_ms=5000, *, reachable_only=False, modulus=1):
    """Check interval preimages and the least step. Check the initial state with pick."""
    audit, inputs = transition(model, timeout_ms)
    require(type(reachable_only) is bool, "expected a Boolean reachability flag")
    require(type(modulus) is int and 1 <= modulus <= 2**31, "expected Int32 residues")
    prev, nxt = audit.symbols["Previous"], audit.symbols["Next"]
    same_class = z.BoolVal(True)
    if modulus > 1:
        require("Residue" not in audit.symbols, "reserved residue field")
        point = audit.witness(audit.feasible, prev % modulus != nxt % modulus)
        if point is not None:
            return counterexample("residue", point, audit.symbols)
        residue = z.Int("Residue")
        audit.symbols["Residue"] = residue
        audit.bounds["Residue"] = z.And(0 <= residue, residue < modulus)
        same_class = prev % modulus == residue

    lo, hi = z.Ints("TargetMin TargetMax")
    audit.symbols.update(TargetMin=lo, TargetMax=hi)
    target = [*inputs, "TargetMin", "TargetMax"]
    args = target + (["Residue"] if modulus > 1 else [])
    for k in ("TargetMin", "TargetMax"):
        audit.bounds[k] = z.substitute(audit.bounds["Next"], (nxt, audit.symbols[k]))
    link = z.And(audit.feasible, lo <= nxt, nxt <= hi)
    possible = z.And(same_class, audit.exists("Next", link))
    for stage, source, order in (("lower", lower, "min"), ("upper", upper, "max")):
        check = audit.method(args, ["Previous"], source, possible, order)
        if check["status"] != "verified":
            return dict(stage=stage, **check)

    # For interior rows only, an earlier row must be able to produce the gap.
    # Fresh variables let that row choose its own inputs, including its window.
    produced = z.BoolVal(True)
    if reachable_only:
        prior = {k: z.Int("$prior_" + k) for k in ["Previous", *inputs]}
        produced = z.substitute(audit.feasible, (nxt, prev),
                                *((audit.symbols[k], x) for k, x in prior.items()))
    left, right = z.Ints("$left $right")
    point = audit.witness(produced, same_class, audit.bounds["TargetMin"], audit.bounds["TargetMax"],
                          z.substitute(possible, (prev, left)), left < prev, prev < right,
                          z.substitute(possible, (prev, right)), z.Not(possible))
    if point is not None:
        fields = {k: audit.symbols[k] for k in args}
        failure = counterexample("hole", point, dict(fields, left=left, hole=prev, right=right))
        if reachable_only:
            failure["producer"] = {k: point.eval(x, model_completion=True).as_long() for k, x in prior.items()}
        return failure
    check = audit.method(["Previous", *target], ["Next"], pick, link, "min")
    return check if check["status"] == "verified" else dict(stage="pick", **check)


@guarded
def forget_upper(model, lower, modulus=1, timeout_ms=5000):
    """Assumes reverse verified this exact method, model and modulus, including overflow.

    Widen only a known nonempty preimage. This does not certify feasibility after
    dropping an upper bound from a potentially empty suffix.
    """
    audit, inputs = transition(model, timeout_ms)
    require(type(modulus) is int and 1 <= modulus <= 2**31, "expected Int32 residues")
    fields = {k: audit.symbols[k] for k in inputs}
    domain = [audit.bounds[k] for k in inputs]
    for key in ("TargetMin", "TargetMax"):
        fields[key] = z.Int(key)
        domain.append(z.substitute(audit.bounds["Next"], (audit.symbols["Next"], fields[key])))
    if modulus > 1:
        require("Residue" not in fields, "reserved residue field")
        fields["Residue"] = z.Int("Residue")
        domain.append(z.And(0 <= fields["Residue"], fields["Residue"] < modulus))

    found, result = Parser(lower, fields).method(["Previous"])
    value = result["Previous"]
    widen = (fields["TargetMax"], z.IntVal(model["rules"]["Next.max"][2]))
    relaxed = z.substitute(value, widen)
    still_found = z.substitute(found, widen)
    point = audit.witness(*domain, found, z.Or(z.Not(still_found), value != relaxed))
    if point is None:
        return {"status": "verified"}
    failure = counterexample("depends_on_upper", point, fields)
    failure["returned"] = {"Previous": point.eval(value).as_long()}
    failure["alternative"] = ({"Previous": point.eval(relaxed).as_long()}
                              if z.is_true(point.eval(still_found)) else None)
    return failure
