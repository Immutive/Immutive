"""Semantics of the accepted C# fragment and inductive verification conditions."""
from dataclasses import dataclass

import z3 as z

from solve import Unknown, solve, solver

MIN, MAX = -(1 << 31), (1 << 31)-1
F, R = z.BitVecs("free revision", 32)
A = z.Bool("reserve")
ROOT = (2, 0)
VALID = z.And(0 <= F, F <= 2)
ERRORS = {1: 'OverflowException', 2: 'DivideByZeroException'}


def bv(n):
    return z.BitVecVal(n, 32)


def fault(n):
    return z.BitVecVal(n, 2)


OK = fault(0)


def first(*errors):
    result = OK
    for e in reversed(errors):
        result = z.If(e == OK, result, e)
    return result


def evaluate(expr, env):
    if type(expr) is int:
        return bv(expr), OK
    if type(expr) is bool:
        return z.BoolVal(expr), OK
    if isinstance(expr, str):
        return env[expr], OK

    op, *args = expr
    x, ex = evaluate(args[0], env)
    if op == '!':
        return z.Not(x), ex
    if op in ('neg', 'checkedneg'):
        return -x, first(ex, z.If(x == MIN, fault(1), OK) if op == 'checkedneg' else OK)
    y, ey = evaluate(args[1], env)
    if op == '?:':
        other, err = evaluate(args[2], env)
        return z.If(x, y, other), first(ex, z.If(x, ey, err))
    if op == '&&':
        return z.And(x, y), first(ex, z.If(x, ey, OK))
    if op == '||':
        return z.Or(x, y), first(ex, z.If(x, OK, ey))

    extra = OK
    if op in ('+', '-', 'checked+', 'checked-'):
        # 33 bits are sufficient to represent the mathematical sum/difference.
        a, b = z.SignExt(1, x), z.SignExt(1, y)
        exact = a+b if op.endswith('+') else a-b
        value = z.Extract(31, 0, exact)
        if op.startswith('checked'):
            extra = z.If(z.SignExt(1, value) != exact, fault(1), OK)
    elif op in ('/', '%'):
        value = x/y if op == '/' else z.SRem(x, y)
        extra = z.If(y == 0, fault(2), z.If(z.And(x == MIN, y == -1), fault(1), OK))
    elif op == '&':
        value = x & y
    elif op == '==':
        value = x == y
    elif op == '!=':
        value = x != y
    elif op == '<':
        value = x < y
    elif op == '<=':
        value = x <= y
    elif op == '>':
        value = x > y
    elif op == '>=':
        value = x >= y
    else:
        raise Unknown('unsupported expression ' + op)
    return value, first(ex, ey, extra)


def at(term, free, revision, action=None):
    """Simultaneous substitution into one state expression."""
    assignments = [(F, bv(free) if type(free) is int else free),
                   (R, bv(revision) if type(revision) is int else revision)]
    if action is not None:
        assignments.append((A, z.BoolVal(action) if type(action) is bool else action))
    return z.simplify(z.substitute(term, *assignments))


def find(condition):
    """None strictly means UNSAT. Timeouts propagate as Unknown."""
    s = solver()
    s.add(condition)
    if not solve(s):
        return None
    m = s.model()
    def read(x):
        v = m.eval(x, model_completion=True)
        return z.is_true(v) if z.is_bool(v) else v.as_signed_long()
    return read(F), read(R), read(A)


@dataclass
class Step:
    free: object
    revision: object
    reply: object
    error: object

    @staticmethod
    def from_ir(ir):
        env = {'Free': F, 'Revision': R, 'reserve': A}
        faults = []
        for name, expr in ir['locals']:
            value, error = evaluate(expr, env)
            env[name] = z.simplify(value)
            faults.append(error)
        values, errors = zip(*(evaluate(e, env) for e in ir['result']))
        return Step(*map(z.simplify, values), z.simplify(first(*faults, *errors)))

    def run(self, f, r, a):
        error = at(self.error, f, r, a).as_long()
        if error:
            return ERRORS[error]
        return [at(self.free, f, r, a).as_signed_long(),
                at(self.revision, f, r, a).as_signed_long(),
                z.is_true(at(self.reply, f, r, a))]


def contract(step, weak=False):
    """Independent requirements for every valid state, without a reference implementation."""
    request = z.If(A, z.BitVecVal(-1, 33), z.BitVecVal(1, 33))
    old = z.SignExt(1, F)
    proposed = old + request
    feasible = z.And(proposed >= 0, proposed <= 2)
    safety = z.And(step.error == OK, step.free >= 0, step.free <= 2)
    if weak:
        return safety
    # Specify revision separately from externally visible replies.
    next_version = z.If(R == MAX, bv(MIN), R+1)
    return z.And(safety, step.reply == feasible,
                 z.SignExt(1, step.free) == z.If(feasible, proposed, old),
                 step.revision == next_version)


def violation(step, weak=False):
    if not z.is_true(at(VALID, *ROOT)):
        raise ValueError('invalid initial state')
    return find(z.And(VALID, z.Not(contract(step, weak))))


def direct(original, candidate):
    """Sufficient simulation: equal valid Free, revisions either arbitrary or equal.
    A failed inductive relation alone is not a reachable disagreement.
    """
    if not z.is_true(at(VALID, *ROOT)):
        raise ValueError('invalid initial state')
    other_r = z.BitVec('other_revision', 32)
    for same in (True, False):
        def rhs(t):
            return t if same else z.substitute(t, (R, other_r))
        consequent = z.And(
            original.error == OK, rhs(candidate.error) == OK,
            original.reply == rhs(candidate.reply),
            original.free == rhs(candidate.free),
            at(VALID, original.free, original.revision),
            original.revision == candidate.revision if same else True)
        if find(z.And(VALID, z.Not(consequent))) is None:
            return 'EQUAL (all fields)' if same else 'EQUAL (free only)'
    return 'UNPROVED'
