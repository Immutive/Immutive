"""Differential checks and deliberate changes, run after the reference freeze."""
from collections import deque
from copy import deepcopy
from itertools import product
import json
from pathlib import Path

import z3 as z

from bridge import Host
from experiment import SOURCE, validate
from quotient import certify, derive, inductive, replay
from solve import Unknown, solve, trace
from symbolic import F, R, A, MIN, MAX, OK, Step, ROOT, direct, find, violation


def require(ok, context):
    if not ok:
        raise ValueError(context)


def replace(source, old, new):
    require(source.count(old) == 1, 'invalid change')
    return source.replace(old, new)


def compare_rows(host, step, rows):
    actual = host.ask(rows=rows)
    expected = [step.run(*row) for row in rows]
    require(json.dumps(expected) == json.dumps(actual), (rows, actual, expected))
    return actual


def arithmetic(host, source):
    inputs = list(product([MIN, -2, -1, 0, 1, 2, MAX], repeat=2))
    rows = [[x, y, a] for x, y in inputs for a in (False, True)]
    changes = [
        'checked(state.Revision + 1)', 'state.Revision + 1', '-state.Revision',
        'checked(-state.Revision)', 'checked(state.Free - state.Revision)',
        'state.Free / state.Revision', 'state.Free % state.Revision',
        'state.Revision & 3', 'state.Revision == 0 ? 0 : state.Free / state.Revision',
        'reserve && state.Revision != 0 ? state.Free % state.Revision : 1',
        'state.Revision == 0 || 1 / state.Revision <= 0 ? 7 : -7',
        'checked(unchecked(state.Free + 1) - (-state.Revision))',
        'checked(state.Free + 1) + 1 / state.Revision',
        '1 / state.Revision + checked(state.Free + 1)',
        'state.Free >= 0 && state.Revision < 0 ? int.MinValue : int.MaxValue',
    ]
    for expression in changes:
        step = Step.from_ir(host.ask(source=replace(source, 'unchecked(state.Revision + 1)', expression)))
        compare_rows(host, step, rows)
    print('numeric and evaluation-order comparisons', len(rows)*len(changes))
    for key in ('Provider.Read()', 'System.Environment.TickCount', '1L', '(int)state.Free'):
        try:
            host.ask(source=replace(source, 'unchecked(state.Revision + 1)', key))
        except Unknown:
            try:
                host.ask(word='A')
            except Unknown:
                continue
        raise ValueError('unsupported or stale implementation executed')
    print('unsupported, external, stale binding rejected')

    class Timeout:
        def check(self):
            return z.unknown

        def reason_unknown(self):
            return 'timeout (injected)'
    try:
        solve(Timeout())
    except Unknown as exc:
        print(exc, 'UNKNOWN')
    else:
        raise ValueError('timeout was not propagated')


def concrete_minimum(host):
    # Enumerate the small masked case only. These are actual .NET calls.
    seen = {ROOT: 0}
    todo = deque([ROOT])
    rows = []
    while todo:
        f, r = todo.popleft()
        row = []
        for u, v, ok in host.ask(rows=[[f, r, True], [f, r, False]]):
            if (u, v) not in seen:
                seen[u, v] = len(seen)
                todo.append((u, v))
            row.extend([seen[u, v], int(ok)])
        rows.append(row)
        require(len(seen) <= 48, 'small census exceeded')
    labels = [0]*len(rows)
    while True:
        ids = {}
        next_labels = []
        for a, x, b, y in rows:
            key = (labels[a], x, labels[b], y)
            next_labels.append(ids.setdefault(key, len(ids)))
        if next_labels == labels:
            break
        labels = next_labels
    reduced = [None]*len(ids)
    for q, (a, x, b, y) in zip(labels, rows):
        reduced[q] = [labels[a], x, labels[b], y]
    return len(rows), reduced


def small(host, source, changes):
    for name, code in [('Seats', source), *changes]:
        for mask in (1, 3, 15):
            tiny = replace(code, 'unchecked(state.Revision + 1)', f'(state.Revision + 1) & {mask}')
            p = Step.from_ir(host.ask(source=tiny))
            proof = derive(p)
            width = certify(p, proof)
            total, reduced = concrete_minimum(host)
            require(proof['table'] == reduced and width == len(reduced), (name, mask, proof))
            print('small', name, 'mask', mask, 'reachable', total, 'minimum', width, 'exact')


def controls(host, original, table, suite, source, changes):
    condition = 'state.Free > 0'
    cases = [
        ('Rewritten', condition, 'state.Free != 0', 'PASS', 'PROVED'),
        ('LastSeat', condition, 'state.Free > 1', 'FAIL', 'SAT'),
        ('NoCounter', 'unchecked(state.Revision + 1)', 'state.Revision', 'PASS', 'SAT'),
        ('Parity', condition, condition + ' && (state.Revision & 1) == 0', 'OUTSIDE', 'SAT'),
        ('Thirteenth', condition, condition + ' && state.Revision != 12', 'OUTSIDE', 'SAT'),
        ('Distant', condition, condition + ' && state.Revision != int.MaxValue', 'UNKNOWN', 'SAT'),
        ('Overflow', 'unchecked(state.Revision + 1)', 'checked(state.Revision + 1)', 'UNKNOWN', 'SAT'),
        ('Guarded', condition, condition + ' && 1 / state.Free >= 0', 'PASS', 'PROVED'),
        ('ZeroDivision', condition, '1 / state.Free >= 0 && ' + condition, 'UNKNOWN', 'SAT')
    ]
    trials = [(name, code, 'FAIL', 'SAT') for name, code in changes]
    trials += [(name, replace(source, old, new), expected, law)
               for name, old, new, expected, law in cases]
    for name, code, expected, law in trials:
        candidate = Step.from_ir(host.ask(source=code))
        bad = violation(candidate)
        require((bad is None) == (law == 'PROVED'), name)
        if bad is not None:
            # SAT on the entire specified domain need not be a reachable trace.
            compare_rows(host, candidate, [bad])
        failed = [w for w, out in suite.items() if host.ask(word=w) != out]
        related = direct(original, candidate)
        if name == 'LastSeat':
            require(violation(candidate, weak=True) is None, name)
            require(direct(candidate, candidate).startswith('EQUAL'), name)
            print('both implementations wrong: equal; range invariant holds; exact contract fails')
        if name == 'NoCounter':
            require(related == 'EQUAL (free only)', related)
        if name in ('Distant', 'Thirteenth', 'Overflow'):
            require(not failed, 'expected a blind spot')
        try:
            # A different intermediate SMT model can change the number of
            # refinements needed. Give the 12-prefix control a larger budget.
            proof = derive(candidate, budget=64 if name == 'Thirteenth' else 16)
            width = certify(candidate, proof)
            if width > len(table):
                status, detail = 'OUTSIDE', 'at least ' + str(width)
            else:
                require(proof['table'] is not None, name)
                status, detail = ('FAIL' if failed else 'PASS'), str(width)
                require((status == 'PASS') == related.startswith('EQUAL'), name)
        except Unknown as e:
            status, detail = 'UNKNOWN', str(e)
        require(status == expected, (name, status, detail))
        witness = '' if bad is None else f' {bad} -> {candidate.run(*bad)}'
        print(name, 'suite alone', 'DIFF' if failed else 'same', 'guarded', status, detail,
              'direct', related, 'contract', law + witness)
        if name in ('Distant', 'Thirteenth'):
            threshold = 12 if name == 'Thirteenth' else MAX
            # From (2,0), any k rejected cancellations reach (2,k mod 2^32).
            # Check the induction step, then replay the critical call in .NET.
            require(find(z.And(F == 2, z.Not(A), z.Or(candidate.error != OK, candidate.reply,
                    candidate.free != 2, candidate.revision != R+1))) is None, 'prefix induction')
            require(find(z.And(F >= 0, F <= 2, R != threshold, z.Or(
                candidate.free != original.free, candidate.revision != original.revision,
                candidate.reply != original.reply, candidate.error != OK))) is None, 'earlier change')
            inductive(candidate, [[0, 1, 2], None])
            point = (2, threshold, True)
            require(compare_rows(host, candidate, [point])[0][-1] is False, 'C# counterexample')
            require(original.run(*point)[-1] is True, 'expected success')
            if threshold == 12:
                word = 'B'*12 + 'A'
                require(host.ask(word=word) != trace(table, word), '13-step replay')
            # Four reachable histories and pairwise distinguishable suffixes.
            signatures = []
            for f, r in [(2, 0), (1, 1), (0, 2), (2, threshold)]:
                u, v, first = candidate.run(f, r, True)
                signatures.append((first, candidate.run(u, v, True)[2], candidate.run(f, r, False)[2]))
            require(len(set(signatures)) == 4, 'lower bound')
            print(name, f'first mismatch at step {threshold+1}; witness B^{threshold}A;',
                  'inductive prefix; replayed final call; independent lower bound >= 4')


def main():
    with Host() as host:
        original, table, suite = validate(host)
        source = SOURCE.read_text()
        changes = [(c['name'], replace(source, c['old'], c['new']))
                   for c in json.loads(Path('heldout.json').read_text())]
        require(len(set(code for _, code in changes)) == 4 and len(changes) == 4, 'held-out changes')
        proof = derive(original)
        require(proof['table'] == table, 'fresh table')
        for field in ('box', 'access', 'table'):
            corrupt = deepcopy(proof)
            if field == 'box':
                corrupt['box'][0] = [0, 1]
            elif field == 'access':
                corrupt['access'][1] = ''
            else:
                corrupt['table'][0][1] = 0
            try:
                certify(original, corrupt)
            except ValueError:
                continue
            raise ValueError('tampering accepted')
        print('corrupt initial coverage, access and edge rejected')
        arithmetic(host, source)
        small(host, source, changes)
        controls(host, original, table, suite, source, changes)
    print('verified')


if __name__ == '__main__':
    main()
