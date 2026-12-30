"""#361. Finite, deterministic two-input receivers. No production cache or CI changes."""
from dataclasses import dataclass, field, replace
from itertools import product
from pathlib import Path
from statistics import median
from time import thread_time_ns
import gc
import json
import random
import subprocess
import sys
import tracemalloc
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))
from eng import integration_inputs as sites

# Use the original #54 direct relation, reachability traversal and unsafe control verbatim.
REV = 'a5835c5c5131a30f435e5b96b196b24139b4f27d13b8e1146ffc48c177bbf2e5'
SOURCE = 'docs/experiments/pdd/followup/retry/recheck.py'
pdd = {'__name__': 'previous_recheck'}
exec(compile(subprocess.check_output(['git', 'show', REV + ':' + SOURCE], cwd=ROOT),
             SOURCE, 'exec'), pdd)
Machine, certify, direct = (pdd[k] for k in ('Machine', 'certify', 'direct'))


def mapping(pairs):
    return (type(pairs) is tuple and
            all(type(p) is tuple and len(p) == 2 and all(type(v) is str for v in p) for p in pairs)
            and len(dict(pairs)) == len(pairs))


def machine_ok(m):
    if type(m) is not Machine or type(m.rows) is not tuple or len(m.rows) % 2 or not mapping(m.external):
        return False
    size = len(m.rows) // 2
    return (type(m.initial) is int and 0 <= m.initial < size and
            all(type(r) is tuple and len(r) == 2 and type(r[0]) is str and
                type(r[1]) is int and 0 <= r[1] < size for r in m.rows))


@dataclass(frozen=True)
class Check:
    rule: Machine
    implementation: Machine
    observation: tuple = ()
    scope: str = 'create/reload'
    valid: bool = field(init=False)

    def __post_init__(self):
        # Validate each newly supplied immutable model before admitting it into the cache.
        ok = (type(self.scope) is str and bool(self.scope) and mapping(self.observation)
              and machine_ok(self.rule) and machine_ok(self.implementation))
        object.__setattr__(self, 'valid', ok)


def compare(case, prior=None):
    if not case.valid:
        return ('unknown', None), {}, 0
    # Only local steps are portable. A new initial state or edge changes the reachable pairs.
    path, reused, steps = certify(case.rule, case.implementation, case.observation, prior)
    return ('equal' if path is None else 'different', path), steps, len(steps) - reused


def check_changes():
    # Abstract the interrupted creation in Ledger.UnconfirmedCreate. Delivery = create attempt,
    # Query = reload. An advanced revision after a lost reply must not rebase the draft.
    base = Machine((('Lost', 1), ('Loaded', 0), ('Verify', 1), ('Verify', 1),
                    ('Saved', 2), ('Loaded', 2)))
    before = Check(base, base)
    alias = (('Loaded', 'Verify'),)
    hidden = base.change(3, ('Loaded', 1))
    tests = [
        ('implementation', before, replace(before, implementation=hidden), 'DQ'),
        ('specification', before, replace(before, rule=hidden), 'DQ'),
        ('initial', before, replace(before, implementation=replace(base, initial=1)), 'D'),
        ('redirect', before, replace(before, implementation=base.change(0, ('Lost', 2))), 'DD'),
        ('cycle', before, replace(before, implementation=base.change(3, ('Verify', 0))), 'DQD'),
        ('external', before, replace(before, implementation=replace(base, external=alias)), 'Q'),
        ('observation', Check(base, hidden, alias), Check(base, hidden), 'DQ'),
        ('unreachable', before, replace(before, implementation=base.change(5, ('Lost', 0))), None),
        ('evicted', before, before, None),
    ]
    false_pass = 0
    for label, old, new, expected in tests:
        decision, prior, _ = compare(old)
        assert decision == ('equal', None)
        if label == 'evicted':
            prior = None
        answer, evidence, checked = compare(new, prior)
        full, rebuilt, _ = compare(new)
        assert (answer == full and answer[1] == expected and evidence == rebuilt and
                direct(new.rule, new.implementation, new.observation) == (expected is None))
        unsafe = prior and pdd['unsafe'](new.rule, new.implementation, prior)
        false_pass += int(bool(unsafe) and expected is not None)
        print(label, expected or 'equal', checked, '/', len(evidence), 'old-only', unsafe)
    prior = compare(before)[1]
    for change in (dict(scope=None), dict(observation=None),
                   dict(implementation=replace(base, external=None))):
        assert compare(replace(before, **change), prior)[0][0] == 'unknown'
    assert false_pass == 5
    malformed = [Machine(()), Machine((('Lost', -1), ('Verify', -1))),
                 replace(base, initial=3), Machine(base.rows[:-1]), Machine(list(base.rows)),
                 replace(base, external=[]), replace(base, external=(('a', 'b'), ('a', 'c'))),
                 Machine((('Lost', True), ('Verify', 0)))]
    for bad in malformed:
        assert compare(Check(bad, bad), prior)[0][0] == fast(Check(bad, bad)) == 'unknown'
    for method in ('full', 'exact', 'block', 'steps'):
        saved = evaluate((before,), method)[1]
        batch = tuple(Check(base, bad) for bad in malformed)
        assert evaluate(batch, method, saved)[0] == ['unknown'] * len(batch)
        assert evaluate((Check(base, hidden),), method, saved)[0] == ['different']
        # Neither an earlier pass nor a new scope can turn an unknown observation into a pass.
        assert evaluate((replace(before, observation=None),), method, saved)[0] == ['unknown']
    print('old-only false passes', false_pass, 'unknown 3, invalid', len(malformed))

    # Independent elimination checks successive edits, including using evidence of a failure.
    rnd = random.Random(361)
    prior = compare(before)[1]
    count = 0
    for _ in range(1000):
        def machine():
            rows = tuple((rnd.choice(('Lost', 'Verify', 'Loaded')), rnd.randrange(3)) for _ in range(6))
            return Machine(rows, rnd.randrange(3), rnd.choice(((), alias)))
        x = machine()
        y = x.change(rnd.randrange(6), (rnd.choice(('Lost', 'Loaded')), rnd.randrange(3)))
        case = Check(x, y, rnd.choice(((), alias)))
        answer, prior, _ = compare(case, prior)
        assert answer == compare(case)[0] and (answer[0] == 'equal') == direct(x, y, case.observation)
        assert answer[0] == fast(case)
        count += answer[0] == 'different'
    print('seed 361: 1000 matched, different', count)


def pages():
    # Exercise the existing release-independent harness with synthetic immutable manifests.
    rev = subprocess.check_output(['git', 'rev-parse', REV], cwd=ROOT, text=True).strip()
    base = subprocess.check_output(['git', 'rev-parse', REV + '^'], cwd=ROOT, text=True).strip()
    manifest = json.dumps(dict(mode='pages', commit=base, nextCommits=dict.fromkeys(sites.ALL, base)))
    def git(*args):
        assert args == ('show', 'fixture:portal.json')
        return manifest
    with patch.object(sites, 'git', git), patch.object(sites, 'diff', return_value={sites.INV, sites.SV}):
        for status, live, expected in [(200, manifest, {sites.IMM, sites.VC}),
                                       (503, manifest, set()), (200, '{}', set())]:
            assert sites.reusable('fixture', base, rev, lambda: (status, live)) == expected
        older = subprocess.check_output(['git', 'rev-parse', REV + '^^'], cwd=ROOT, text=True).strip()
        assert not sites.reusable('fixture', base, older, lambda: (200, manifest))
    assert sites.affected(['M', 'products/StructuralView/src/Immutive.Invariants/X.cs']) == {sites.SV, sites.INV}
    assert sites.affected(['M', 'examples/ConfigurationEditor/Model.cs']) == sites.ALL
    print('harness: manifest/availability/ancestry + source routing matched 6')


def fast(case):
    # Handwritten direct product walk, no evidence retained, early exit on first mismatch.
    if not case.valid:
        return 'unknown'
    a, b = case.rule, case.implementation
    if a == b:
        return 'equal'
    left, right, view = map(dict, (a.external, b.external, case.observation))
    todo, seen = [(a.initial, b.initial)], set()
    while todo:
        pair = todo.pop()
        if pair in seen:
            continue
        seen.add(pair)
        i, j = pair
        for k in (0, 1):
            x, s = a.rows[2*i+k]
            y, t = b.rows[2*j+k]
            x, y = left.get(x, x), right.get(y, y)
            if view.get(x, x) != view.get(y, y):
                return 'different'
            todo.append((s, t))
    return 'equal'


def evaluate(cases, method, old=None):
    # A batch has independent obligations, with a manually selected block size of eight.
    # Only in-process, immutable, fully known cases are eligible for exact reuse.
    answers, previous, rechecked = [], [], 0
    for i, case in enumerate(cases):
        last = old[i] if old and i < len(old) else None
        if method == 'block' and i % 8 == 0:
            clean = bool(old) and all(j < len(old) and old[j][0] == cases[j]
                                      for j in range(i, min(i+8, len(cases))))
        if last and case.valid and ((method == 'block' and clean) or (method == 'exact' and case == last[0])):
            answers.append(last[1])
            previous.append(last)
            continue
        rechecked += 1
        steps = None
        if method == 'steps':
            same = last and case.scope is not None and case.scope == last[0].scope
            answer, steps, _ = compare(case, last[2] if same else None)
            result = answer[0]
        else:
            result = fast(case)
        answers.append(result)
        if method != 'full':
            previous.append((case, result, steps))
    return answers, previous, rechecked


def crosscheck():
    # Additional finite controls picked during independent review. Mutations mix old scopes
    # and observation maps with a different initial state and a previously unseen next state.
    samples = 0
    for rows in product(tuple(product(('Y', 'N'), range(2))), repeat=4):
        for start in range(2):
            m = Machine(rows, start)
            before = Check(m, m)
            flip = m.change(0, ('N' if rows[0][0] == 'Y' else 'Y', 1-rows[0][1]))
            cases = [Check(m, replace(m, initial=1-start)), Check(m, flip),
                     Check(m, flip, (('N', 'Y'),)), Check(m, flip, scope='recovery')]
            expected = ['equal' if direct(c.rule, c.implementation, c.observation) else 'different'
                        for c in cases]
            for method in ('full', 'block', 'exact', 'steps'):
                saved = evaluate((before,)*4, method)[1]
                assert evaluate(cases, method, saved)[0] == expected
                samples += len(cases)
    print('two-state controls matched', samples)


def bench():
    def measure(f, n):
        times = []
        for _ in range(7):
            start = thread_time_ns()
            for _ in range(n):
                f()
            times.append((thread_time_ns()-start) / (n * 1000))
        return median(times)
    print('size depth method build_us cache_B update_us: 0,1,25%,100% [rechecked]')
    for size, depth in ((8, 2), (128, 2), (128, 32)):
        # A ring models successive retries. The extra unreachable row defeats literal equality.
        m = Machine(tuple(x for i in range(depth) for x in
                          (('Lost', (i+1) % depth), ('Verify', i))) + (('Skip', 0), ('Verify', 0)))
        old = tuple(Check(m, m.change(2*depth, ('Lost', 0))) for _ in range(size))
        new = replace(old[0], implementation=old[0].implementation.change(2*depth-1, ('Loaded', 0)))
        n = max(1, 500 // (size * depth))
        _, evidence, _ = compare(old[0])
        _, changed_evidence, _ = compare(new, evidence)
        print('reachable steps before/after', len(evidence), len(changed_evidence))
        def prepare():
            return tuple(replace(case) for case in old)
        print('validate_us', size, depth, f'{measure(prepare, n):.2f}')
        for method in ('full', 'block', 'exact', 'steps'):
            build = measure(lambda: evaluate(old, method), n)
            gc.collect()
            tracemalloc.start()
            saved = evaluate(old, method)[1]
            gc.collect()
            retained = tracemalloc.get_traced_memory()[0]
            tracemalloc.stop()
            result = []
            for changed in (0, 1, size//4, size):
                def operation():
                    cases = tuple(replace(new) for _ in range(changed)) + old[changed:]
                    return evaluate(cases, method, saved)
                answers, _, count = operation()
                assert answers == ['different'] * changed + ['equal'] * (size-changed)
                result.append(f'{measure(operation, n):.2f}[{count}]')
            print(size, depth, method, f'{build:.2f}', retained, *result)


if __name__ == '__main__':
    if not __debug__:
        raise RuntimeError('Assertions required')
    check_changes()
    pages()
    crosscheck()
    bench()
