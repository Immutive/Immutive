"""Check one bit of advance information directly against the extracted rules."""
import z3 as z

from verify import Audit, Parser, guarded, original, require


@guarded
def inspect(model, first, future, later, assumption, options, question, response, timeout_ms=8000):
    audit = Audit(model, timeout_ms)
    roles = {first, future, later}
    require(len(roles) == 3 and roles <= audit.symbols.keys(), "invalid stages")
    pair = ["OptionA", "OptionB"]
    require(not (set(pair + ["Signal"]) & audit.symbols.keys()), "reserved field name")
    params = {k: x for k, x in audit.symbols.items() if k not in roles}
    observed = params | {future: audit.symbols[future]}
    allowed = z.And(audit.bounds[future], original(model["rules"][assumption], observed, []))
    a, b, signal = z.Ints("OptionA OptionB Signal")
    audit.symbols.update(OptionA=a, OptionB=b, Signal=signal)
    # Even a non-bit Int32 supplied as the signal must lead to rejection.
    audit.bounds["Signal"] = z.And(signal >= -2**31, signal < 2**31)

    def at(expression, choice):
        return z.substitute(expression, (audit.symbols[first], choice))

    # The response may vary with the observation. The two actions must not.
    possible = audit.exists(later, audit.feasible)
    gap = z.And(allowed, z.Not(at(possible, a)), z.Not(at(possible, b)))
    covers = z.And(at(audit.bounds[first], a), at(audit.bounds[first], b),
                   audit.exists(future, allowed), z.Not(audit.exists(future, gap)))
    result = audit.method(list(params), pair, options, covers, "min")
    if result["status"] != "verified":
        return dict(stage="options", **result)

    # Use only the already verified pair. Reconstruct both downstream contracts
    # from the original rules, including the priority of A whenever both work.
    found, choices = Parser(options, params).method(pair)
    one, two = (choices[k] for k in pair)
    correct = z.And(found, allowed, signal == z.If(at(possible, one), 0, 1))
    result = audit.method(list(observed), ["Signal"], question, correct, "any")
    if result["status"] != "verified":
        return dict(stage="question", **result)
    fulfil = z.And(correct, at(audit.feasible, z.If(signal == 0, one, two)))
    result = audit.method([*params, "Signal", future], [later], response, fulfil, "min")
    return result if result["status"] == "verified" else dict(stage="response", **result)


@guarded
def classify(model, first, future, later, assumption, source, before, options, hindsight, timeout_ms=8000):
    """Compose guards only after their soundness and completeness checks have passed."""
    audit = Audit(model, timeout_ms)
    params = {k: x for k, x in audit.symbols.items() if k not in (first, future, later)}
    observed = params | {future: audit.symbols[future]}
    require("Need" not in audit.symbols, "reserved classification field")
    code = z.Int("Need")
    audit.symbols.update(Need=code)
    allowed = z.And(audit.bounds[future], original(model["rules"][assumption], observed, []))
    blind, _ = Parser(before, params).method([first])
    bit, _ = Parser(options, params).method(["OptionA", "OptionB"])
    informed, _ = Parser(hindsight, observed).method([first, later])
    missing = audit.exists(future, z.And(allowed, z.Not(informed)))
    expected = z.If(blind, 0, z.If(bit, 1, z.If(missing, -1, 2)))
    valid = z.And(audit.exists(future, allowed), code == expected)
    return audit.method(list(params), ["Need"], source, valid, "any")
