"""Check the entire C# verdict table by explicit exploration for each mask."""

import csv
from graphlib import CycleError, TopologicalSorter
from itertools import product
import sys


JOBS = ("Print", "Import", "Replace", "ReplaceOnce")
LOGGED, SOUND, DURABLE, RETAINED, DEDUP, CURRENT, FENCE = (1, 2, 4, 8, 16, 32, 64)


def policies():
    yield "Fresh"
    for actions in product("SQH", repeat=3):
        yield "".join(actions)


def moves(state, policy, mask):
    """Yield (can occur after recovery, successor) for every allowed step."""
    action, count, receipt, pending = state
    fresh = policy == "Fresh"
    send_timeout, query_timeout, missing = "SSS" if fresh else policy

    if receipt and (not mask & DURABLE or not mask & RETAINED):
        yield False, (action, count, False, pending)

    # Dispatch the old request, the current request, or either if both exist.
    # A pending message must be drained first after recovery.
    for old in (True, False):
        if not (pending if old else action == "S"):
            continue
        queued = pending and not old
        success = action if old else "D"
        lost = action if old else send_timeout
        outcomes = []
        if receipt and not fresh:
            outcomes.append(count)  # Same-key replay can reuse the result.
        if fresh or not receipt or not mask & DEDUP:
            updated = min(count + 1, 2)  # All four goals distinguish 0, 1, 2+.
            outcomes.append(updated)
            if not mask & LOGGED:
                yield False, (lost, updated, receipt, queued)
            if not mask & SOUND:
                yield False, (lost, count, True, queued)
        for n in outcomes:
            yield not queued, (success, n, True, queued)
            if not old:
                yield False, (lost, n, True, queued)

    if action == "S":
        yield False, (send_timeout, count, receipt, pending)
        if not pending:
            yield False, (send_timeout, count, receipt, True)
    elif action == "Q":
        yield False, (query_timeout, count, receipt, pending)
        if receipt:
            yield not pending, ("D", count, receipt, pending)
        if not receipt or not mask & CURRENT:
            yield not pending, (missing, count, receipt, False)
            if pending and not mask & FENCE:
                yield False, (missing, count, receipt, True)
    elif action == "H":
        yield not pending, state


def outcome(job, policy, mask):
    """Saturate unrestricted reachability, then test the healthy subgraph for cycles."""
    todo = [("S", 0, False, False)]
    seen = set()
    healthy = TopologicalSorter()
    safe = 1
    while todo:
        state = todo.pop()
        if state in seen:
            continue
        seen.add(state)
        action, count, _, _ = state
        if (job != "Replace" and count > 1) or (action == "D" and count == 0):
            safe = 0
            continue  # Invalid prefixes are terminal, not examples of waiting.
        for reliable, target in moves(state, policy, mask):
            todo.append(target)
            if reliable:
                healthy.add(target, state)

    # A cycle can be traversed forever from an arbitrary reachable prefix.
    # D has no outgoing healthy step after draining any old message.
    try:
        healthy.prepare()
    except CycleError:
        return safe, 0
    return safe, 1


def check(path):
    expected = set(product(JOBS, policies(), range(128)))
    size = len(expected)
    with open(path, encoding="utf-8-sig", newline="") as file:
        table = csv.reader(file)
        if next(table, None) != ["job", "policy", "mask", "safe", "progress"]:
            raise ValueError("Unexpected verdict table header")
        for job, policy, mask, safe, progress in table:
            key = job, policy, int(mask)
            if key not in expected:
                raise ValueError(f"Unexpected or duplicate row {key}")
            expected.remove(key)
            verdict = tuple(map(str, outcome(*key)))
            if verdict != (safe, progress):
                raise ValueError(f"{key} expected {verdict}, got {(safe, progress)}")
    if expected:
        raise ValueError(f"{len(expected)} missing rows, including {min(expected)}")
    print(f"Explicit graphs agree on safety and progress for all {size} rows.")


if __name__ == "__main__":
    check(sys.argv[1])
