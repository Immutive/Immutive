"""Synthesize complete resettable Mealy tests. No changed source is read."""
import argparse
from itertools import product
import json
from pathlib import Path
import time

import z3 as z

MAX_STEPS = 24  # resource limit on synthesis, never used to justify the result


class Unknown(Exception):
    pass


def solve(s):
    status = s.check()
    if status == z.unknown:
        raise Unknown(s.reason_unknown())
    return status == z.sat


def solver():
    s = z.SolverFor("QF_BV")
    s.set(timeout=20000)
    return s


def pick(q, values):
    v = values[-1]
    for i in reversed(range(len(values) - 1)):
        v = z.If(q == i, values[i], v)
    return v


def move(table, q, a):
    """A is true. Columns are successor, reply for A, then for B."""
    def field(j):
        return pick(q, [z.If(a, row[j], row[j+2]) for row in table])
    return field(0), field(1)


def bits(n):
    return max(1, (n - 1).bit_length())


def concrete(rows):
    return [(z.BitVecVal(u, bits(len(rows))), z.BoolVal(bool(v)),
             z.BitVecVal(w, bits(len(rows))), z.BoolVal(bool(x)))
            for u, v, w, x in rows]


def differs(left, right, actions, resets):
    # Reset before the chosen action. Check intermediate replies as well.
    x = z.BitVecVal(0, bits(len(left)))
    y = z.BitVecVal(0, bits(len(right)))
    differences = []
    for a, r in zip(actions, resets, strict=True):
        x, u = move(left, z.If(r, 0, x), a)
        y, v = move(right, z.If(r, 0, y), a)
        differences.append(u != v)
    return z.Or(*differences)


def horizon(ref):
    # Refining the disjoint union starts with one block and splits at
    # most 2n - 1 times. A shorter witness extends to a word this long.
    return 2 * len(ref) - 1


def adversary(ref, suite):
    """Find any <=n-state stationary implementation passing all tests but wrong."""
    s, n = solver(), len(ref)
    candidate = []
    for i in range(n):
        row = []
        for a in 'AB':
            q = z.BitVec(f'q{i}{a}', bits(n))
            s.add(z.ULE(q, n - 1))
            row.extend((q, z.Bool(f'r{i}{a}')))
        candidate.append(row)
    left = concrete(ref)
    for word in suite:
        s.add(z.Not(differs(left, candidate, [c == 'A' for c in word], [False]*len(word))))
    h = horizon(ref)
    s.add(differs(left, candidate, [z.Bool(f'w{i}') for i in range(h)], [False]*h))
    if not solve(s):
        return None
    model = s.model()
    def value(e):
        v = model.eval(e, model_completion=True)
        return int(z.is_true(v)) if z.is_bool(v) else v.as_long()
    return [[value(e) for e in row] for row in candidate]


def trace(table, word):
    q, out = 0, ''
    for c in word:
        j = 0 if c == 'A' else 2
        q, bit = table[q][j:j+2]
        out += str(bit)
    return out


def words(h):
    for d in range(1, h+1):
        for w in product("AB", repeat=d):
            yield ''.join(w)


class Tape:
    """All ordered suites of exactly k steps, including arbitrary reset positions."""
    def __init__(self, ref, limit, k, witnesses, max_cases=None):
        self.ref, self.s = concrete(ref), solver()
        self.actions = [z.Bool(f'a{i}') for i in range(k)]
        self.reset = [z.Bool(f'b{i}') for i in range(k)]
        if k:
            self.s.add(self.reset[0])
        if limit:
            for start in range(1, k-limit+1):
                self.s.add(z.Or(*self.reset[start:start+limit]))
        if max_cases is not None and k:
            self.s.add(z.AtMost(*self.reset, max_cases))
        for table in witnesses:
            self.require(table)

    def require(self, table):
        self.s.add(differs(self.ref, concrete(table), self.actions, self.reset))

    def propose(self):
        if not solve(self.s):
            return None
        model = self.s.model()
        suite = []
        for a, reset in zip(self.actions, self.reset):
            if z.is_true(model.eval(reset, model_completion=True)):
                suite.append('')
            suite[-1] += 'A' if z.is_true(model.eval(a, model_completion=True)) else 'B'
        return sorted(suite)


def generate(ref, limit):
    witnesses = []
    for k in range(1, MAX_STEPS+1):
        tape = Tape(ref, limit, k, witnesses)
        best = None
        while (suite := tape.propose()) is not None:
            bad = adversary(ref, suite)
            if bad is None:
                best = suite
                tape.s.add(z.AtMost(*tape.reset, len(best)-1))
            else:
                if bad in witnesses or any(trace(ref, w) != trace(bad, w) for w in suite):
                    raise ValueError('inconsistent counterexample')
                witnesses.append(bad)
                tape.require(bad)
        if best is not None:
            return dict(limit=limit, cases={w: trace(ref, w) for w in best}, witnesses=witnesses)
    raise Unknown("generation budget exceeded")


def check_table(rows, n):
    if not isinstance(rows, list) or len(rows) != n:
        raise ValueError("wrong state count")
    for row in rows:
        if len(row) != 4 or any(type(v) is not int or not 0 <= v < (2 if i%2 else n)
                                for i, v in enumerate(row)):
            raise ValueError("invalid transition")


def check_bound(model):
    """Check the exported map, and ask Z3 whether any smaller congruence works."""
    raw, reduced, labels = model['Raw'], model['Reduced'], model['Classes']
    n, width = len(raw), len(reduced)
    check_table(raw, n)
    check_table(reduced, width)
    if not 1 <= width <= n <= model['Product'] or model['Width'] != width:
        raise ValueError("bad width")
    reached = {0}
    todo = [0]
    while todo:
        for q in raw[todo.pop()][::2]:
            if q not in reached:
                todo.append(q)
                reached.add(q)
    if len(reached) != n or len(labels) != n or labels[0] != 0 or set(labels) != set(range(width)):
        raise ValueError("invalid certificate domain")
    for i, (a, x, b, y) in enumerate(raw):
        if [labels[a], x, labels[b], y] != reduced[labels[i]]:
            raise ValueError("inconsistent certificate")

    if n > 64:
        raise Unknown("pairwise SMT audit budget exceeded")
    s = solver()
    c = [z.BitVec(f'c{i}', bits(width)) for i in range(n)]
    for i in range(n):
        for j in range(i):
            for a in (0, 2):
                same = c[raw[i][a]] == c[raw[j][a]] if raw[i][a+1] == raw[j][a+1] else False
                s.add(z.Implies(c[i] == c[j], same))
    s.push()
    s.add(*(v == label for v, label in zip(c, labels)))
    if not solve(s):
        raise ValueError("invalid state map")
    s.pop()
    if width > 1:
        s.add(*(z.ULT(v, width-1) for v in c))
        if solve(s):
            raise ValueError("smaller quotient exists")
    return reduced


def verify(ref, limit, artifact):
    """Replay the three claims from scratch with no dependence on search history."""
    check_table(ref, len(ref))
    cases, witnesses = artifact['cases'], artifact['witnesses']
    k = sum(map(len, cases))
    if not cases or artifact['limit'] != limit or not 0 < k <= MAX_STEPS:
        raise ValueError('bad suite')
    for w, expected in cases.items():
        if not w or set(w)-set('AB') or (limit and len(w) > limit) or trace(ref, w) != expected:
            raise ValueError('bad test or expected reply')
    for t in witnesses:
        check_table(t, len(ref))
        if not any(trace(ref, w) != trace(t, w) for w in words(horizon(ref))):
            raise ValueError('equivalent witness')
    if adversary(ref, cases) is not None:
        raise ValueError('incomplete tests')
    # Any shorter suite can be padded with one-step cases to k-1.
    if Tape(ref, limit, k-1, witnesses).propose() is not None:
        raise ValueError('missing lower bound for steps')
    if Tape(ref, limit, k, witnesses, len(cases)-1).propose() is not None:
        raise ValueError('missing lower bound for cases')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('mode', choices=['generate', 'check', 'bounds'])
    parser.add_argument('models', type=Path)
    parser.add_argument('folder', type=Path, nargs='?')
    args = parser.parse_args()
    print("Z3", z.get_version_string())
    for name, model in json.loads(args.models.read_text()).items():
        ref = check_bound(model)
        print(name, "reachable", len(model['Raw']), "width", len(ref), "map SAT, smaller impossible")
        if args.mode == 'bounds':
            continue
        if not 1 <= len(ref) <= 3:
            raise Unknown("unsupported reference width")
        check_table(ref, len(ref))
        for label, limit in [('capped', horizon(ref)), ('free', 0)]:
            path = args.folder / f'{name}.{label}.json'
            start = time.perf_counter()
            if args.mode == 'generate':
                item = generate(ref, limit)
                path.parent.mkdir(parents=True, exist_ok=True)
                with path.open('x') as f:
                    json.dump(item, f, separators=(',', ':'))
                    f.write('\n')
            item = json.loads(path.read_text())
            verify(ref, limit, item)
            cases = item['cases']
            print(name, label, "steps", sum(map(len, cases)), "cases", len(cases),
                  cases, "lower-bound models", len(item["witnesses"]),
                  "miss/shorter/fewer UNSAT", f'{time.perf_counter()-start:.3f}s', flush=True)


if __name__ == '__main__':
    try:
        main()
    except Unknown as e:
        raise SystemExit(f'UNKNOWN: {e}')
