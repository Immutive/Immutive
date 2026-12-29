"""Cross-check the finite protocol and admission policies without calling the C# engine."""

import csv
from itertools import product
from pathlib import Path
import sys


CASES = ("Edit", "Device", "Import", "Report")
MODES = ("Keyed", "Overwrite", "Unprotected", "Blind", "Assumed")
START = ("Idle", 0)


def protocol(mode):
    """Construct the relation directly from the possible numbers of writes."""
    retry = mode in ("Keyed", "Blind", "Overwrite")
    # The second write stands for two or more. Only an unkeyed retry can get there.
    positive = (1, 2) if mode in ("Blind", "Overwrite") else (1,)
    edges = {(START, "Accept", ("Ready", 0)),
             (("Ready", 0), "Arm", ("Sending", 0))}
    for writes in positive:
        edges.add((("Ack", writes), "Commit", ("Done", writes)))
        edges.add((("Ack", writes), "LostReply", ("Uncertain", writes)))
    for writes in (0, *positive):
        uncertain = ("Uncertain", writes)
        if retry:
            edges.add((uncertain, "Retry", ("Sending", writes)))
        elif mode == "Unprotected":
            edges.add((uncertain, "Stop", ("Review", writes)))
        else:
            edges.add((uncertain, "Guess", ("Done", writes)))
        if retry or writes == 0:
            after = 1 if mode == "Keyed" else min(2, writes + 1)
            edges.add((("Sending", writes), "Apply", ("Ack", after)))

    nodes = {s for s, _, _ in edges} | {t for _, _, t in edges}
    for phase, writes in nodes:
        after = "Uncertain" if phase in ("Sending", "Ack") else phase
        edges.add(((phase, writes), "PowerLoss", (after, writes)))
    return edges


def verdict(case, edges):
    """Check all prefixes and compute the reliable suffix by backward reachability."""
    nodes = {source for source, _, _ in edges}
    reachable = {START}
    while extra := {t for s, _, t in edges if s in reachable} - reachable:
        reachable.update(extra)
    if reachable != nodes:
        raise ValueError("Reference relation contains an unreachable or missing node")

    reliable = [(s, t) for s, action, t in edges if action not in ("PowerLoss", "LostReply")]
    for node in nodes:
        if sum(s == node for s, _ in reliable) != int(node[0] not in ("Done", "Review")):
            raise ValueError(f"Expected deterministic recovery at {node}")

    def converges(terminals):
        reached = {s for s in nodes if s[0] in terminals}
        while extra := {s for s, t in reliable if t in reached} - reached:
            reached.update(extra)
        return reached == nodes

    # Identical replacement is sufficient only for edit and report.
    safe = ("Done", 0) not in nodes and (
        case in ("Edit", "Report") or all(writes <= 1 for _, writes in nodes))
    return int(safe), int(converges({"Done"})), int(converges({"Done", "Review"}))


def counts():
    # A keyed job is idle, done, or in one of six active states. The active
    # states have seven local edges in total (including LostReply), idle one.
    # Each tuple also has one global power loss, including self-loops.
    for n in range(1, 6):
        # All tuples are reachable: first arm just the jobs needing Uncertain
        # with zero writes and cut power, then build the rest without a cut.
        yield n, "Parallel", 8**n, (n + 1) * 8**n
        # At most one active job. Other jobs are independently idle or done.
        choices = n * 2**(n - 1)
        yield n, "Serial", 2**n + 6 * choices, 2**n + 14 * choices
        # Completed jobs form a prefix. Only the next job may be active.
        yield n, "Ordered", n + 1 + 6 * n, n + 1 + 14 * n


def compare(path, header, expected):
    missing = {tuple(map(str, row)) for row in expected}
    size = len(missing)
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = csv.reader(stream, strict=True)
        if next(rows, None) != header.split(","):
            raise ValueError(f"{path.name}: unexpected header")
        for row in rows:
            key = tuple(row)
            if key not in missing:
                raise ValueError(f"{path.name}:{rows.line_num}: duplicate or unexpected row {row}")
            missing.remove(key)
    if missing:
        raise ValueError(f"{path.name}: missing {len(missing)} rows including {min(missing)}")
    return size


def check(folder):
    graph = []
    verdicts = []
    for case, mode in product(CASES, MODES):
        edges = protocol(mode)
        graph.extend((case, mode, *s, a, *t) for s, a, t in edges)
        verdicts.append((case, mode, *verdict(case, edges)))
    transitions = compare(folder / "graph.csv", "case,mode,phase,writes,action,toPhase,toWrites", graph)
    results = compare(folder / "verdicts.csv", "case,mode,safe,complete,quiescent", verdicts)
    sizes = compare(folder / "counts.csv", "jobs,policy,states,edges", counts())
    print(f"Independent checks passed: {transitions} transitions, {results} verdicts, {sizes} graph sizes.")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 -B oracle.py <evidence-dir>")
    check(Path(sys.argv[1]))
