"""Independent counterexample search over a generated C# method and extracted rules.

Check Int32 safety of original expressions throughout the declared box. For
the generated subset, check arithmetic on reachable C# paths, including the
null guard and checked conversions to Int32.
"""
import operator
import re
from functools import wraps
from time import monotonic_ns

import z3 as z


_COMPARE = {"==": operator.eq, "!=": operator.ne, "<": operator.lt,
            "<=": operator.le, ">": operator.gt, ">=": operator.ge}
_ARITH = {"+": operator.add, "-": operator.sub, "*": operator.mul}
_IR = dict(Equals="==", NotEquals="!=", LessThan="<", LessThanOrEqual="<=",
           GreaterThan=">", GreaterThanOrEqual=">=", ConditionalAnd="&&",
           ConditionalOr="||", Add="+", Subtract="-", Multiply="*")


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def binary(op, a, b):
    if op in ("&&", "||"):
        require(z.is_bool(a) and z.is_bool(b), "expected Boolean operands")
        return (z.And if op == "&&" else z.Or)(a, b)
    if op in ("==", "!=") and z.is_bool(a) and z.is_bool(b):
        return _COMPARE[op](a, b)
    require(z.is_int(a) and z.is_int(b), "expected integer operands")
    if op == "*":
        require(z.is_int_value(z.simplify(a)) or z.is_int_value(z.simplify(b)),
                "nonconstant product")
    return (_COMPARE if op in _COMPARE else _ARITH)[op](a, b)


def outside(term, bits):
    require(z.is_int(term), "expected integer")
    high = 1 << (bits - 1)
    return z.Or(term < -high, term >= high)


def original(term, variables, unsafe):
    if isinstance(term, str):
        return variables[term]
    if type(term) is int and -2**31 <= term < 2**31:
        return z.IntVal(term)
    if type(term) is bool:
        return z.BoolVal(term)
    require(isinstance(term, list), "invalid IR")
    if len(term) == 2 and term[0] == "Not":
        return z.Not(original(term[1], variables, unsafe))
    op, lhs, rhs = term
    result = binary(_IR[op], original(lhs, variables, unsafe), original(rhs, variables, unsafe))
    if _IR[op] in _ARITH:
        unsafe.append(outside(result, 32))
    return result


class Parser:
    def __init__(self, source, inputs):
        self.tokens = re.findall(r"\w+|<=|>=|==|!=|&&|\|\||\S", source)
        self.tokens.reverse()
        self.inputs = inputs
        self.overflow = []

    def take(self, pattern):
        for expected in pattern.split():
            actual = self.tokens.pop()
            require(actual == expected, f"expected {expected}, got {actual}")

    def fits(self, active, term, bits):
        self.overflow.append(z.And(active, outside(term, bits)))
        return term

    def expr(self, active):
        t = self.tokens.pop()
        if t in ("true", "false"):
            return z.BoolVal(t == "true")
        if re.fullmatch(r"[0-9]+L", t):
            require(int(t[:-1]) < 2**63, "literal exceeds Int64")
            return z.IntVal(t[:-1])
        if t == "-":
            return self.fits(active, -self.expr(active), 64)
        if t in ("Floor", "Mod", "Math"):
            if t == "Math":
                self.take(".")
                t = self.tokens.pop()
                require(t in ("Min", "Max"), "unknown Math method")
            self.take("(")
            a = self.expr(active)
            self.take(",")
            b = self.expr(active)
            self.take(")")
            require(z.is_int(a) and z.is_int(b), "expected long arguments")
            if t in ("Floor", "Mod"):
                b = z.simplify(b)
                require(z.is_int_value(b) and b.as_long() > 0, "expected positive divisor")
                # Positive divisors give floor division and Euclidean remainder.
                return a / b if t == "Floor" else a % b
            return z.If(a <= b if t == "Min" else a >= b, a, b)
        require(t == "(", f"unexpected token {t}")
        if self.tokens[-1] == "long":
            self.take("long )")
            return self.inputs[self.tokens.pop()]
        a = self.expr(active)
        op = self.tokens.pop()
        if op == ")":
            return a
        if op == "?":
            require(z.is_bool(a), "expected condition")
            b = self.expr(z.And(active, a))
            self.take(":")
            c = self.expr(z.And(active, z.Not(a)))
            require(b.sort().eq(c.sort()), "inconsistent branches")
            result = z.If(a, b, c)
        else:
            live = active
            if op in ("&&", "||"):
                live = z.And(active, a if op == "&&" else z.Not(a))
            result = binary(op, a, self.expr(live))
            if op in _ARITH:
                self.fits(active, result, 64)
        self.take(")")
        return result

    def method(self, outputs):
        multiple = len(outputs) > 1
        self.take("public static")
        self.take("( " + " , ".join("int " + x for x in outputs) + " )" if multiple else "int")
        self.take("?")
        require(re.fullmatch(r"[A-Za-z_]\w*", self.tokens.pop()), "expected method name")
        self.take("( " + " , ".join("int " + x for x in self.inputs) + " ) {")
        self.take("if ( !")
        guard = self.expr(z.BoolVal(True))
        require(z.is_bool(guard), "expected guard")
        self.take(") return null ; return")
        if multiple:
            self.take("(")
        result = {}
        for i, name in enumerate(outputs):
            if i:
                self.take(",")
            self.take("checked ( ( int )")
            result[name] = self.fits(guard, self.expr(guard), 32)
            self.take(")")
        if multiple:
            self.take(")")
        self.take("; }")
        require(not self.tokens, "unexpected trailing code")
        return guard, result


class Inconclusive(Exception):
    pass


class Audit:
    def __init__(self, model, timeout_ms):
        require(type(timeout_ms) is int and 0 <= timeout_ms < 2**31, "invalid timeout")
        self.deadline = monotonic_ns() + timeout_ms * 1_000_000
        axes, rules = model["axes"], model["rules"]
        require("unsupported" not in model and all(v == "int" for v in axes.values()), "expected Int32 model")
        self.symbols = {k: z.Int(k) for k in axes}
        self.bounds = {}
        for key, x in self.symbols.items():
            low, high = rules[key + ".min"], rules[key + ".max"]
            require(low[:2] == ["GreaterThanOrEqual", key] and high[:2] == ["LessThanOrEqual", key]
                    and type(low[2]) is type(high[2]) is int and -2**31 <= low[2] <= high[2] < 2**31,
                    "invalid Int32 range")
            self.bounds[key] = z.And(x >= low[2], x <= high[2])
        unsafe = []
        self.rules = {k: original(r, self.symbols, unsafe) for k, r in rules.items()}
        self.feasible = z.And(*self.rules.values())
        if self.witness(*self.bounds.values(), z.Or(*unsafe)) is not None:
            raise ValueError("possible Int32 overflow in original rules")

    def remaining(self):
        ms = (self.deadline - monotonic_ns() + 999_999) // 1_000_000
        if ms <= 0:
            raise TimeoutError("verification budget exhausted")
        return ms

    def witness(self, *formulas):
        solver = z.Solver()
        solver.add(*formulas)
        solver.set(timeout=self.remaining())
        answer = solver.check()
        if answer == z.unknown:
            raise Inconclusive(solver.reason_unknown())
        return solver.model() if answer == z.sat else None

    def exists(self, name, condition):
        tactic = z.TryFor(z.Tactic("qe"), self.remaining())
        return tactic(z.Exists(self.symbols[name], condition)).as_expr()

    def method(self, inputs, outputs, source, feasible, order):
        require(order in ("min", "max", "any"), "unsupported order")
        require(outputs and len(set(outputs)) == len(outputs), "invalid outputs")
        require(len(inputs) == len(set(inputs)) and not set(inputs).intersection(outputs),
                "duplicate or overlapping input and output fields")
        xs = {k: self.symbols[k] for k in inputs}
        ys = {k: self.symbols[k] for k in outputs}
        domain = [self.bounds[k] for k in xs]
        parser = Parser(source, xs)
        guard, returned = parser.method(outputs)
        valid = z.substitute(feasible, *((ys[k], returned[k]) for k in outputs))
        checks = [("overflow", z.Or(*parser.overflow)),
                  ("invalid", z.And(guard, z.Not(valid))),
                  ("missing", z.And(z.Not(guard), feasible))]
        if order != "any":
            better = z.BoolVal(False)
            for key in reversed(outputs):
                a, b = ys[key], returned[key]
                better = z.Or(a < b if order == "min" else a > b, z.And(a == b, better))
            checks.append(("suboptimal", z.And(guard, feasible, better)))

        for kind, condition in checks:
            point = self.witness(*domain, condition)
            if point is None:
                continue

            def values(expressions):
                return {k: point.eval(v, model_completion=True).as_long() for k, v in expressions.items()}

            return {"status": "counterexample", "kind": kind, "inputs": values(xs),
                    "returned": values(returned) if kind in ("invalid", "suboptimal") else None,
                    "alternative": values(ys) if kind in ("missing", "suboptimal") else None}
        return {"status": "verified"}


def guarded(function):
    @wraps(function)
    def run(*args, **kwargs):
        try:
            return function(*args, **kwargs)
        except (TimeoutError, Inconclusive, z.Z3Exception) as exc:
            message = str(exc)
            timed_out = isinstance(exc, TimeoutError) or "timeout" in message or "canceled" in message
            return {"status": "timeout" if timed_out else "unknown", "reason": message}
        except (KeyError, ValueError, TypeError, IndexError, RecursionError) as exc:
            return {"status": "unsupported", "reason": str(exc)}
    return run


@guarded
def check(model, outputs, source, *, order="min", timeout_ms=5000):
    """A verified result means all counterexample queries were unsatisfiable."""
    audit = Audit(model, timeout_ms)
    outputs = [outputs] if isinstance(outputs, str) else outputs
    inputs = [k for k in audit.symbols if k not in outputs]
    return audit.method(inputs, outputs, source, audit.feasible, order)


@guarded
def online(model, first, future, later, assumption, before, after, spoiling, timeout_ms=5000):
    """Verify two decisions separated by one uncontrollable observation.

    Prepare only when some observation is possible and every allowed observation
    admits a response. A spoiling observation certifies that no response works.
    """
    audit = Audit(model, timeout_ms)
    decisions = {first, future, later}
    require(len(decisions) == 3 and decisions <= audit.symbols.keys(), "invalid stages")
    inputs = [k for k in audit.symbols if k not in decisions]
    # Restrict the assumption's vocabulary. It cannot depend on either decision.
    available = {k: audit.symbols[k] for k in inputs + [future]}
    allowed = z.And(audit.bounds[future], original(model["rules"][assumption], available, []))
    bad = z.And(allowed, z.Not(audit.exists(later, audit.feasible)))
    robust = z.And(audit.bounds[first], audit.exists(future, allowed), z.Not(audit.exists(future, bad)))
    stages = [
        ("before", inputs, first, before, robust, "min"),
        ("after", inputs + [first, future], later, after, z.And(robust, audit.feasible), "min"),
        ("spoiling", inputs + [first], future, spoiling, bad, "any"),
    ]
    for stage, args, output, source, relation, order in stages:
        result = audit.method(args, [output], source, relation, order)
        if result["status"] != "verified":
            return dict(stage=stage, **result)
    return {"status": "verified"}
