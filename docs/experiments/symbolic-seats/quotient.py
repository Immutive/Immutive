"""Infer an inductive envelope and refine only reachable reply classes."""
import z3 as z

from solve import Unknown
from symbolic import A, F, R, OK, ROOT, at, find


def inside(values, term):
    if values is None:
        return z.BoolVal(True)
    return z.Or(*(term == x for x in values))


def predicate(box):
    return z.And(inside(box[0], F), inside(box[1], R))


def envelope(step, limit=4):
    # Project a post-image onto each coordinate. Widen any growing set to
    # the full Int32 domain and revisit both coordinates after every change.
    box = [[x] for x in ROOT]
    while True:
        for i, out in enumerate((step.free, step.revision)):
            if box[i] is None:
                continue
            m = find(z.And(predicate(box), step.error == OK, z.Not(inside(box[i], out))))
            if m is not None:
                box[i].append(step.run(*m)[i])
                box[i].sort()
                if len(box[i]) > limit:
                    box[i] = None
                break
        else:
            return box


def inductive(step, box):
    inv = predicate(box)
    if not z.is_true(at(inv, *ROOT)):
        raise ValueError('initial state not covered')
    bad = find(z.And(inv, z.Or(step.error != OK, z.Not(at(inv, step.free, step.revision)))))
    if bad is not None:
        raise Unknown(f'unsafe envelope at {bad}: {step.run(*bad)}')
    return inv


def signature(features, pair):
    return tuple(z.is_true(at(term, *pair)) for term in features.values())


def cell(features, key):
    return z.And(*(term == bit for term, bit in zip(features.values(), key, strict=True)))


def advance(step, action):
    return tuple(at(term, F, R, action) for term in (step.free, step.revision, step.reply))


def derive(step, budget=16, width_limit=3):
    box = envelope(step)
    inv = inductive(step, box)
    features = {}  # word -> Boolean reply to its last action, as a function of state
    moves = {c: advance(step, c == 'A') for c in 'AB'}
    while True:
        # Each representative is genuinely reachable by its recorded word.
        reps = [(ROOT, '')]
        numbers = {signature(features, ROOT): 0}
        rows = []
        split = None
        for pair, access in reps:
            key = signature(features, pair)
            here = z.And(inv, cell(features, key))
            row = []
            for c, (f, r, reply) in moves.items():
                u, v, result = step.run(*pair, c == 'A')
                target = signature(features, (u, v))
                futures = {c: reply, **{c+w: at(t, f, r) for w, t in features.items()}}
                expected = (result, *target)
                # One query covers all integers in this cell. Even a difference
                # in an unreachable portion may refine a cell, never a lower bound.
                witness = find(z.And(here, z.Not(cell(futures, expected))))
                if witness is not None:
                    other = signature(futures, witness[:2])
                    split = next((w, futures[w]) for w, x, y in zip(futures, expected, other) if x != y)
                    break
                if target not in numbers:
                    numbers[target] = len(reps)
                    reps.append(((u, v), access+c))
                    if len(reps) > width_limit:
                        return dict(box=box, words=list(features), access=[w for _, w in reps], table=None)
                row.extend([numbers[target], int(result)])
            if split:
                break
            rows.append(row)
        if split is None:
            return dict(box=box, words=list(features), access=[w for _, w in reps], table=rows)
        if len(features) >= budget:
            raise Unknown('refinement budget reached')
        word, term = split
        if word in features:
            raise ValueError('non-progressing split')
        features[word] = term


def replay(step, word):
    pair = ROOT
    replies = ''
    for c in word:
        if c not in 'AB':
            raise ValueError('invalid input')
        u, v, ok = step.run(*pair, c == 'A')
        pair = u, v
        replies += str(int(ok))
    return pair, replies


def certify(step, proof):
    """Rebuild predicates only from saved input words. No search decisions required."""
    inv = inductive(step, proof['box'])
    access, table = proof['access'], proof['table']
    if not access or access[0] != '':
        raise ValueError('bad reset')
    features = {}
    for word in proof['words']:
        if not word or set(word)-set('AB'):
            raise ValueError('invalid observation')
        f, r = F, R
        for c in word:
            a = c == 'A'
            reply = at(step.reply, f, r, a)
            f, r = at(step.free, f, r, a), at(step.revision, f, r, a)
        features[word] = reply
    keys = [signature(features, replay(step, w)[0]) for w in access]
    if len(set(keys)) != len(keys):
        raise ValueError('states not pairwise distinguishable')
    if table is None:
        return len(keys)  # lower bound only
    if len(table) != len(keys):
        raise ValueError('bad state count')
    for i, row in enumerate(table):
        if len(row) != 4:
            raise ValueError('bad table')
        for j in (0, 2):
            target, answer = row[j:j+2]
            if not 0 <= target < len(keys) or answer not in (0, 1):
                raise ValueError('bad edge')
            f, r, y = advance(step, j == 0)
            loss = z.Or(y != bool(answer), z.Not(at(cell(features, keys[target]), f, r)))
            if find(z.And(inv, cell(features, keys[i]), loss)) is not None:
                raise ValueError('edge not proved')
    return len(keys)
