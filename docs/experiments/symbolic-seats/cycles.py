"""Auxiliary, manually chosen witness families. No state enumeration or test synthesis."""
import z3 as z

from bridge import Host
from experiment import SOURCE
from symbolic import A, F, MAX, OK, R, ROOT, VALID, Step, at, bv, find

COUNT = 3 * (1 << 32)


def theorem(premise, conclusion):
    if find(z.And(premise, z.Not(conclusion))) is not None:
        raise ValueError('auxiliary proof obligation failed')


def path(p, f, r, word):
    output = []
    for c in word:
        a = c == 'A'
        output.append(at(p.reply, f, r, a))
        f, r = at(p.free, f, r, a), at(p.revision, f, r, a)
    return f, r, output


def prove(step, trigger):
    if ROOT != (2, 0):
        raise ValueError('wrong reset')
    # For arbitrary valid inputs, all finite histories stay inside the box.
    theorem(VALID, z.And(step.error == OK, at(VALID, step.free, step.revision),
                        step.revision == R + 1))
    # B at 2 leaves Free unchanged, so B^k at 2 adds k to R by induction.
    theorem(z.And(F == 2, z.Not(A)), z.And(step.free == 2, z.Not(step.reply)))
    # All 3*2^32 states are reachable. For target (f,r), choose the prefix
    # B^k where k is the unsigned representative of r-3-f, then AAA B^f.
    for f in (0, 1, 2):
        k = R - (3+f)
        end, version, _ = path(step, 2, k, 'AAA' + 'B'*f)
        theorem(True, z.And(end == f, version == R))

    # BB distinguishes any two different Free values, regardless of Revision.
    g, s = z.BitVecs('other_free other_revision', 32)
    f1, r1, left = path(step, F, R, 'BB')
    f2, r2, right = path(step, g, s, 'BB')
    valid = z.And(VALID, at(VALID, g, s))
    theorem(valid, z.And(f1 == 2, f2 == 2,
                         z.Implies(F != g, z.Or(*[x != y for x, y in zip(left, right)]))))
    if trigger is None:
        # The reset, access and classification checks for the normal upper
        # bound are in quotient.py. This proves its matching lower bound.
        print('normal reachable', COUNT, 'distinguishable >= 3 (BB)')
        return

    # After BB both sides are at 2. Add k cancellations to put only the
    # left revision on the exceptional value. One A then distinguishes them.
    k = bv(trigger) - r1
    lhs = at(step.reply, 2, r1+k, True)
    rhs = at(step.reply, 2, r2+k, True)
    theorem(z.And(valid, R != s), z.And(z.Not(lhs), rhs))
    print('trigger', trigger, 'reachable', COUNT, 'distinguishable', COUNT,
          '(BB for seats, BB B^k A for unequal revisions)')


if __name__ == '__main__':
    with Host() as host:
        source = SOURCE.read_text()
        for t in [None, 12, MAX]:
            code = source
            if t is not None:
                literal = "int.MaxValue" if t == MAX else str(t)
                code = code.replace('state.Free > 0', f'state.Free > 0 && state.Revision != {literal}')
            prove(Step.from_ir(host.ask(source=code)), t)
