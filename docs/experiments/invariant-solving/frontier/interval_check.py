"""Check an early range signal against the original relation, independently of isl."""
import z3 as z

from verify import Audit, guarded, original, require


@guarded
def inspect(model, first, future, later, assumption, prefix, within, timeout_ms=5000):
    audit = Audit(model, timeout_ms)
    roles = {first, future, later}
    require(len(roles) == 3 and roles <= audit.symbols.keys(), "invalid stages")
    require(not {"Begin", "Through"}.intersection(audit.symbols), "reserved interval field")
    p = [x for x in audit.symbols if x not in roles]
    observed = {k: audit.symbols[k] for k in [*p, future]}
    a, u = audit.symbols[first], audit.symbols[future]
    left, right = z.Ints("Begin Through")
    audit.symbols.update(Begin=left, Through=right)
    allowed = z.And(audit.bounds[future], original(model["rules"][assumption], observed, []))
    for name in ("Begin", "Through"):
        audit.bounds[name] = z.substitute(audit.bounds[future], (u, audit.symbols[name]))

    def permitted(x):
        return z.substitute(allowed, (u, x))

    inside = z.And(left <= u, u <= right, allowed)
    stuck = audit.exists(future, z.And(inside, z.Not(audit.exists(later, audit.feasible))))
    # No projection using the generator. This checks even non-maximal valid subintervals.
    safe = z.And(permitted(left), permitted(right), left <= right,
                 audit.bounds[first], z.Not(stuck))
    cp = audit.method(p + ["Begin"], ["Through", first], prefix, safe, "max")
    if cp["status"] != "verified":
        return dict(stage="prefix", **cp)
    return audit.method(p + ["Begin", "Through", first, future], [later], within,
                        z.And(safe, inside, audit.feasible), "min")
