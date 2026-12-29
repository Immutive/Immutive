"""Enumerate deterministic machines and check their explicit graphs independently."""

import csv
from itertools import product
from pathlib import Path
import sys


JOBS = ("Print", "Import", "Replace", "ReplaceOnce")
BOUNDARIES = ("NoRestart", "Atomic", "Volatile", "Split")


def machines(k):
    # Row = (effect increment, new state on delivery, reply phase, new state on query).
    # Enumeration is a Cartesian product. Encode only to join the C# output.
    rows = list(product((1, 0), range(k), "DSQ", range(k)))
    for machine in product(rows, repeat=k):
        code = 0
        for apply, on_delivery, reply, on_query in reversed(machine):
            code = code * (3 * k) + "DSQ".index(reply) * k + on_query
            code = code * (2 * k) + (1 - apply) * k + on_delivery
        yield code, machine


def successors(machine, boundary, state):
    """Yield (reliable, target). Faults and arbitrary interleavings are prefix-only."""
    phase, pending, count, memory = state
    apply, on_delivery, reply, on_query = machine[memory]
    if boundary == "Volatile":
        yield False, (phase, pending, count, 0)
    # Other restarts and queries lost before arrival are inert prefix steps.

    if phase == "S":
        yield False, ("Q", pending, count, memory)  # request lost
        if not pending:
            yield False, ("Q", True, count, memory)  # request delayed
    if phase == "Q":
        yield False, ("Q", pending, count, on_query)  # reply lost
        yield not pending, (reply, pending, count, on_query)

    # The old delivery can arrive after a retry or even after confirmation.
    for late in (True, False):
        if not (pending if late else phase == "S"):
            continue
        queued = pending and not late
        updated = min(count + apply, 2)
        after = phase if late else "Q"
        yield not queued, (phase if late else "D", queued, updated, on_delivery)
        if not late:
            yield False, (after, queued, updated, on_delivery)
        if apply and boundary == "Split":
            yield False, (after, queued, updated, memory)  # effect only
            yield False, (after, queued, count, on_delivery)  # memory only


def valid(machine, job, boundary):
    # All four goals distinguish zero, one and two-or-more executions.
    # Only repeated assignment without a count constraint tolerates two.
    todo = [("S", False, 0, 0)]
    seen = set()
    finished = set()
    previous = {}
    while todo:
        state = todo.pop()
        if state in seen:
            continue
        seen.add(state)
        phase, pending, count, _ = state
        if (count > 1 and job != "Replace") or (phase == "D" and not count):
            return False
        if phase == "D" and not pending:
            finished.add(state)
        reliable_moves = 0
        for reliable, target in successors(machine, boundary, state):
            todo.append(target)
            if reliable:
                previous.setdefault(target, []).append(state)
                reliable_moves += 1
        if reliable_moves != int(state not in finished):
            raise RuntimeError(f"Expected deterministic recovery at {state}")

    # From every possible disruption prefix, the unique reliable suffix
    # must reach a completed, drained state. Cycles cannot reach this set.
    todo = list(finished)
    while todo:
        for source in previous.get(todo.pop(), ()):
            if source not in finished:
                finished.add(source)
                todo.append(source)
    return seen == finished


def check(path):
    expected = {}
    for k in (1, 2):
        for code, machine in machines(k):
            for job, boundary in product(JOBS, BOUNDARIES):
                expected[job, boundary, k, code] = int(valid(machine, job, boundary))
    total = len(expected)
    if total != len(JOBS) * len(BOUNDARIES) * (6 + 24**2):
        raise RuntimeError("Incomplete machine enumeration")
    good = sum(expected.values())
    with Path(path).open(encoding="utf-8-sig", newline="") as file:
        rows = csv.reader(file)
        if next(rows, None) != ["job", "boundary", "states", "code", "valid"]:
            raise ValueError("Unexpected verdict header")
        for job, boundary, k, code, result in rows:
            key = job, boundary, int(k), int(code)
            if key not in expected:
                raise ValueError(f"Duplicate or unknown machine {key}")
            wanted = expected.pop(key)
            if result != str(wanted):
                raise ValueError(f"{key} expected {wanted}, got {result}")
    if expected:
        raise ValueError(f"Missing {len(expected)} rows including {min(expected)}")
    print(f"Independent graph check agreed on {total} verdicts ({good} valid).")


if __name__ == "__main__":
    check(sys.argv[1])
