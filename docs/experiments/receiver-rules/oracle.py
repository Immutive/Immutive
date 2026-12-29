"""Check the C# search by enumerating every nonempty action table from scratch."""

import csv
from graphlib import CycleError, TopologicalSorter
from itertools import product
from pathlib import Path
import sys


JOBS = ("Print", "Import", "Replace", "ReplaceOnce")
VIEWS = ("Full", "QueryOnly", "NoAge", "QueryNoAge", "Volatile", "Blind")


def delivery(view, old, record):
    age = old and view in ("Full", "Volatile", "QueryOnly")
    known = record and view in ("Full", "Volatile", "NoAge")
    return 2 * (2 * age + known)


def query(view, record):
    return 11 if record and view != "Blind" else 8


def policies(view):
    groups = {(delivery(view, age, seen), 2) for age, seen in product((0, 1), repeat=2)}
    groups.update((query(view, seen), 3) for seen in (0, 1))
    options = [[subset << pos for subset in range(1, 1 << width)] for pos, width in sorted(groups)]
    for table in product(*options):
        yield sum(table)


def moves(view, state):
    """Yield (action bit or zero for environment, reliable, next state)."""
    phase, n, record, slot = state
    if view == "Volatile" and record:
        yield 0, False, (phase, n, False, slot)

    # Draining a delayed message takes priority only once the channel recovers.
    if slot:
        apply = 1 << delivery(view, slot == "Past", record)
        yield apply, True, (phase, min(n + 1, 2), True, None)
        yield apply * 2, True, (phase, n, record, None)

    if phase == "S":
        yield 0, False, ("Q", n, record, slot)
        if not slot:
            yield 0, False, ("Q", n, record, "Open")
        apply = 1 << delivery(view, False, record)
        for reply in ("D", "Q"):  # acknowledgement received or lost
            reliable = not slot and reply == "D"
            yield apply, reliable, (reply, min(n + 1, 2), True, slot)
            yield apply * 2, reliable, (reply, n, record, slot)

    if phase == "Q":
        yield 0, False, state  # request lost
        after = "Past" if slot else None
        for offset, reply in enumerate(("D", "S", "Q")):
            bit = 1 << (query(view, record) + offset)
            yield bit, False, ("Q", n, record, after)  # reply lost
            yield bit, not slot, (reply, n, record, after)


def check_policy(job, view, mask):
    # Return None for failure, else the reachable subgraph. Only Replace
    # tolerates multiple effects. All four require an effect before success.
    todo = [("S", 0, False, None)]
    reached = set()
    edges = set()
    healthy = TopologicalSorter()
    while todo:
        state = todo.pop()
        if state in reached:
            continue
        reached.add(state)
        phase, n, _, slot = state
        if n > 1 and job != "Replace" or phase == "D" and n == 0:
            return None
        can_finish = phase == "D" and not slot
        for bit, reliable, dest in moves(view, state):
            if bit and not mask & bit:
                continue
            edges.add((state, bit, reliable, dest))
            todo.append(dest)
            if reliable:
                can_finish = True  # at least one reliable move
                healthy.add(dest, state)
        if not can_finish:
            return None
    # From any reachable prefix, a cycle can postpone completion forever.
    try:
        healthy.prepare()
    except CycleError:
        return None
    return edges


def enumerate_case(job, view):
    verdicts, valid = {}, {}
    for mask in policies(view):
        edges = check_policy(job, view, mask)
        verdicts[mask] = int(edges is not None)
        if edges is not None:
            valid[mask] = edges

    # Compare the concrete labelled edges of reachable subgraphs. Any extra
    # edge gives a finite history absent from the other policy. First drop
    # proper action subsets, including restrictions only on unreachable rows.
    frontier = {}
    for mask, edges in valid.items():
        if any(mask != other and mask & other == mask for other in valid):
            continue
        if any(edges < other for other in valid.values()):
            continue
        frontier[mask] = sum({bit for _, bit, _, _ in edges})
    return verdicts, frontier


def compare(path, column, expected):
    with path.open(encoding="utf-8-sig", newline="") as rows:
        reader = csv.reader(rows)
        if next(reader, None) != ["job", "view", "mask", column]:
            raise ValueError(f"Unexpected {path.name} header")
        for job, view, mask, actual in reader:
            key = job, view, int(mask)
            if key not in expected:
                raise ValueError(f"Unexpected or duplicate row in {path.name}: {key}")
            want = expected.pop(key)
            if str(want) != actual:
                raise ValueError(f"{key} expected {column}={want}, got {actual}")
    if expected:
        raise ValueError(f"{len(expected)} rows missing in {path.name}, including {min(expected)}")


def check(directory):
    directory = Path(directory)
    verdicts, maxima = {}, {}
    for job, view in product(JOBS, VIEWS):
        table, frontier = enumerate_case(job, view)
        verdicts.update({(job, view, m): v for m, v in table.items()})
        maxima.update({(job, view, m): v for m, v in frontier.items()})
    count, solutions = len(verdicts), len(maxima)
    compare(directory / "verdicts.csv", "valid", verdicts)
    compare(directory / "frontier.csv", "live", maxima)
    print(f"Explicit graphs agree on {count} policies and {solutions} history-maximal rows.")


if __name__ == "__main__":
    check(sys.argv[1])
