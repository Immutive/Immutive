"""Finite deterministic tables. External effects are modelled by known reply maps only."""
from collections import deque
from dataclasses import dataclass, replace
from itertools import product

IDENTITY = ()
MERGE = (("Confirm", "Retry"),)


@dataclass(frozen=True)
class Machine:
    rows: tuple
    initial: int = 0
    external: tuple = IDENTITY

    def change(self, index, value):
        return replace(self, rows=self.rows[:index] + (value,) + self.rows[index + 1:])


def certify(left, right, observer, previous=None):
    # Reconstruct reachability even for unchanged outputs, memoizing only individual steps.
    if left.external is None or right.external is None:
        raise ValueError("Unresolved dependency")
    first = (left.initial, right.initial)
    pending = deque([(first, "")])
    visited, proof = {first}, {}
    reused = 0
    witness = None
    while pending:
        (s, t), history = pending.popleft()
        for event in range(2):
            key = s, t, event
            x, y = left.rows[2*s + event], right.rows[2*t + event]
            stamp = (x, y, left.external, right.external, observer)
            entry = previous.get(key) if previous else None
            if entry and entry[0] == stamp:
                _, equal, pair = entry
                reused += 1
            else:
                def read(m, action):
                    mapped = dict(m.external).get(action, action)
                    return dict(observer).get(mapped, mapped)
                equal = read(left, x[0]) == read(right, y[0])
                pair = x[1], y[1]
            proof[key] = stamp, equal, pair
            path = history + "DQ"[event]
            if not equal and witness is None:
                witness = path
            if pair not in visited:
                visited.add(pair)
                pending.append((pair, path))
    return witness, reused, proof


def direct(left, right, observer):
    # Independent elimination, starting with every state pair, including unreachable ones.
    def outputs(machine):
        remap = dict(machine.external)
        observe = dict(observer)
        return [(observe.get(remap.get(x, x), remap.get(x, x)), t) for x, t in machine.rows]
    a, b = outputs(left), outputs(right)
    relation = set(product(range(len(a)//2), range(len(b)//2)))
    while True:
        keep = {(i, j) for i, j in relation
                if all(a[2*i+k][0] == b[2*j+k][0] and
                       (a[2*i+k][1], b[2*j+k][1]) in relation for k in (0, 1))}
        if relation == keep:
            return (left.initial, right.initial) in keep
        relation = keep


def unsafe(left, right, old):
    # Deliberately incomplete: only re-test the old pairs' replies and assume old external semantics.
    for (s, t, k), (stamp, _, _) in old.items():
        _, _, ext1, ext2, observer = stamp
        a, b = left.rows[2*s+k][0], right.rows[2*t+k][0]
        a, b = dict(ext1).get(a, a), dict(ext2).get(b, b)
        if dict(observer).get(a, a) != dict(observer).get(b, b):
            return False
    return True


def trials(tables, cost=None):
    base = Machine(tables["Print"])
    alt = Machine(tables["PrintRetry"])
    hidden = Machine(base.rows + (("Skip", 2), ("Retry", 2)))
    clone = Machine(base.rows + (("Skip", 2), ("Confirm", 2)))
    broad = Machine((("Skip", 0), ("Confirm", 1), ("Apply", 0), ("Retry", 0)))
    print("case | new checks/total | witness | unsafe | direct/full/incremental us")
    # Each row specifies an independent shortest distinguishing history, or None if equivalent.
    cases = [
        ("unchanged", base, base, IDENTITY, IDENTITY, None),
        ("one reply", base, alt, IDENTITY, IDENTITY, "DQ"),
        ("all rows", base, broad, IDENTITY, IDENTITY, "D"),
        ("equivalent reroute", clone, clone.change(0, ("Apply", 2)), IDENTITY, IDENTITY, None),
        ("new target", hidden, hidden.change(0, ("Apply", 2)), IDENTITY, IDENTITY, "DQ"),
        ("cycle", base, base.change(2, ("Skip", 0)), IDENTITY, IDENTITY, "DDD"),
        ("initial", base, replace(base, initial=1), IDENTITY, IDENTITY, "D"),
        ("external", base, replace(base, external=MERGE), IDENTITY, IDENTITY, "DQ"),
        ("observer", alt, alt, MERGE, IDENTITY, "DQ"),
    ]
    overwrite = Machine(tables["Replace"])
    grouped = [(base, row) for row in cases] + [
        (overwrite, ("replace loses arrival", overwrite, overwrite.change(0, ("Skip", 0)), IDENTITY, IDENTITY, "D")),
        (overwrite, ("replace same", overwrite, overwrite, IDENTITY, IDENTITY, None)),
    ]
    for base, (label, before, after, old_view, view, expected) in grouped:
        old_witness, _, old = certify(base, before, old_view)
        witness, reused, proof = certify(base, after, view, old)
        full, _, complete = certify(base, after, view)
        same = direct(base, after, view)
        naive = unsafe(base, after, old)
        if old_witness or witness != expected or full != witness or complete != proof or same != (witness is None):
            raise RuntimeError((label, witness, full, same))
        if naive != (label not in ("one reply", "all rows", "replace loses arrival")):
            raise RuntimeError("Unexpected negative control " + label)
        timing = ""
        if cost:
            funcs = [lambda: direct(base, after, view), lambda: certify(base, after, view),
                     lambda: certify(base, after, view, old)]
            timing = " / ".join(f"{cost(f):.2f}" for f in funcs)
        print(f"{label} | {len(proof)-reused}/{len(proof)} | {witness or 'equal'} | "
              f"{'FALSE PASS' if naive and not same else 'match'} | {timing}")
    try:
        certify(base, replace(base, external=None), IDENTITY, old)
    except ValueError as error:
        if str(error) == "Unresolved dependency":
            print("unknown external: unsupported")
            return
    raise RuntimeError("Unknown dependency accepted")
