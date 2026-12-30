"""Compare exact #401 transitions to a Cartesian oracle and a single-owner stock model."""

from collections import defaultdict, deque
import csv
from itertools import groupby, product
from math import perm
from pathlib import Path
import subprocess
import tempfile

import oracle


HERE = Path(__file__).resolve().parent
IDLE, READY, DONE = "Idle0", "Ready0", "Done1"
LOCAL = defaultdict(list)
for (phase, writes), action, (target, after) in oracle.protocol("Keyed"):
    LOCAL[f"{phase}{writes}"].append((action, f"{target}{after}"))
RESET = {s: t for s in LOCAL for a, t in LOCAL[s] if a == "PowerLoss"}


def require(ok, detail):
    if not ok:
        raise ValueError(detail)


def vertices(n, policy):
    """Characterize all allowed tuples directly, independent of the C# queue."""
    for state in product(LOCAL, repeat=n):
        done = state.count(DONE)
        active = n - done - state.count(IDLE)
        if policy == "Parallel":
            yield state
        elif active <= 1:
            if policy == "Serial" or (state[:done] == (DONE,) * done and
                                      state[done + active:] == (IDLE,) * (n - done - active)):
                yield state


def edges(state, allowed):
    # Admission follows from membership of the resulting tuple.
    yield -1, "PowerLoss", tuple(RESET[s] for s in state)
    for i, node in enumerate(state):
        for action, target in LOCAL[node]:
            if action != "PowerLoss":
                after = (*state[:i], target, *state[i + 1:])
                if after in allowed:
                    yield i, action, after


def compare(folder):
    # Distinct labels count separately even if they have identical endpoints.
    cases = {(n, policy) for n in range(1, 6) for policy in ("Ordered", "Serial", "Parallel")}
    five = {}
    total = 0
    with (folder / "admission.csv").open(encoding="utf-8-sig", newline="") as stream:
        rows = csv.reader(stream, strict=True)
        require(next(rows) == "jobs,policy,source,slot,action,target".split(","), "Incorrect header")
        for key, group in groupby(rows, lambda r: (int(r[0]), r[1])):
            cases.remove(key)
            allowed = set(vertices(*key))
            missing = allowed.copy()
            count = 0
            for text, outgoing in groupby(group, lambda r: r[2]):
                state = tuple(text.split("|"))
                missing.remove(state)
                expected = set(edges(state, allowed))
                for _, _, _, slot, action, target in outgoing:
                    edge = (int(slot), action, tuple(target.split("|")))
                    require(edge in expected, ("Unexpected transition", key, state, edge))
                    expected.remove(edge)
                    count += 1
                require(not expected, (key, state, expected))
            require(not missing, f"{key} missing {len(missing)} states")
            total += count
            if key[0] == 5:
                five[key[1]] = allowed
                print(f"{key[1]}: {len(allowed)} states, {count} labelled transitions")
    require(not cases, cases)
    print(f"Matched {total} labelled transitions across 15 cases.")
    return five


def shared(n, units):
    """One unit per request. Retain the order of closed IDs, hence their original versions."""
    start = ((), None, IDLE)
    queue = deque([start])
    seen = {start}
    projected = set()
    while queue:
        closed, pending, node = queue.popleft()
        state = tuple(DONE if i in closed else node if pending == i else IDLE for i in range(n))
        projected.add(state)
        require(sum(s.endswith("1") for s in state) <= units, f"Overdrawn: {state}")
        if pending is None:
            # Every new offer uses the current version. Exhausted stock rejects all new offers.
            successors = [(closed, i, READY) for i in range(n) if i not in closed and len(closed) < units]
        else:
            successors = [((*closed, pending), None, IDLE) if after == DONE else (closed, pending, after)
                          for _, after in LOCAL[node]]
        for child in successors:
            if child not in seen:
                seen.add(child)
                queue.append(child)
    # One empty history. For each nonempty permutation the last ID is
    # either complete or in one of the six unfinished phases.
    require(len(seen) == 1 + 7 * sum(perm(n, k) for k in range(1, units + 1)),
            "Missing or extra receipt order")
    print(f"Shared stock {units}: {len(seen)} states with receipt order, {len(projected)} projected")
    return projected


def witnesses(five):
    all_five = shared(5, 5)
    last_unit = shared(5, 1)
    require(all_five == five["Serial"], "Receipt projection disagrees with serial admission")
    require(len(last_unit) == len(five["Ordered"]) == 36, "Expected equal cardinality")

    def accepts(allowed, state):
        return "".join("ABCDE"[i] for i, action, _ in edges(state, allowed) if action == "Accept")

    examples = (
        ((IDLE,) * 5, ("A", "ABCDE", "ABCDE", "ABCDE")),
        (("Sending0",) + (IDLE,) * 4, ("", "", "", "BCDE")),
        (("Uncertain0",) + (IDLE,) * 4, ("", "", "", "BCDE")),
        (("Uncertain1",) + (IDLE,) * 4, ("", "", "", "BCDE")),
        ((DONE,) + (IDLE,) * 4, ("B", "BCDE", "", "BCDE")),
    )
    print("A phase | ordered | shared 5 | shared 1 | independent")
    for state, expected in examples:
        actual = tuple(accepts(model, state)
                       for model in (five["Ordered"], all_five, last_unit, five["Parallel"]))
        require(actual == expected, (state, actual, expected))
        print(" | ".join([state[0], *(s or "-" for s in actual)]))

    # A and B draw from one unit but mistakenly use two independent resources.
    state = (IDLE,) * 5
    path = [(0, "Accept"), (0, "Arm"), (0, "Apply"), (-1, "PowerLoss"),
            (1, "Accept"), (1, "Arm"), (1, "Apply")]
    for step in path:
        state, = (target for i, action, target in edges(state, five["Parallel"]) if (i, action) == step)
    require(state[:2] == ("Uncertain1", "Ack1") and state not in all_five, state)
    print("False independence: A applied, reboot, B applied. Two effects for one unit.")


def main():
    subprocess.run(["dotnet", "build", "Supported.csproj", "-c", "Release"],
                   cwd=HERE, check=True, stdout=subprocess.DEVNULL)
    with tempfile.TemporaryDirectory(dir=HERE / "obj") as temp:
        out = Path(temp)
        subprocess.run(["dotnet", HERE / "bin/Release/net10.0/Supported.dll", "check", out],
                       cwd=HERE, check=True)
        oracle.check(out)
        for name in ["graph.csv", "counts.csv", "verdicts.csv", "witnesses.txt"]:
            require((out / name).read_bytes() == (HERE / "evidence" / name).read_bytes(), name)
        witnesses(compare(out))


if __name__ == "__main__":
    main()
