"""Compare finite observable traces of two states in an extracted contract."""

from collections import defaultdict, deque


def _transitions(model):
    states, inputs, _, _ = model["domains"]
    outgoing = [defaultdict(set) for _ in states]
    enabled = {tuple(pair) for pair in model["enabled"]}
    produced = set()
    for s, q, n, y, e in model["edges"]:
        if (s, q) not in enabled:
            raise ValueError("outcome for a disabled input")
        outgoing[s][q, y, e].add(n)
        produced.add((s, q))

    for s, moves in enumerate(outgoing):
        for q in range(len(inputs)):
            if (s, q) not in produced:
                marker = -2 if (s, q) in enabled else -1
                moves[q, marker, marker] = set()
    return outgoing


def _advance(outgoing, states):
    # The same observation can leave several states possible. Keep them all.
    moves = defaultdict(set)
    for s in states:
        for step, targets in outgoing[s].items():
            moves[step].update(targets)  # Preserve terminal keys with empty targets.
    return moves


def _witness(parents, pair, step, side):
    trace = [list(step)]
    while parents[pair] is not None:
        pair, previous_step = parents[pair]
        trace.append(list(previous_step))
    trace.reverse()
    return {"side": side, "trace": trace}


def distinguish(model, left: int, right: int, budget=4096):
    """Return a shortest trace unique to one side, or None for equal languages.

    Steps are [input, reply, effect]. Disabled inputs end with [-1, -1] as
    reply and effect, enabled inputs lacking a result with [-2, -2]. Ties
    use lexicographic step order. The budget counts expanded subset pairs.
    """
    outgoing = _transitions(model)
    start = (frozenset([left]), frozenset([right]))
    parents = {start: None}
    queue = deque([start])
    while queue:
        if budget <= 0:
            raise OverflowError("trace comparison exceeded the subset-pair budget")
        budget -= 1
        pair = queue.popleft()
        a, b = (_advance(outgoing, states) for states in pair)
        for step in sorted(a.keys() | b.keys()):
            if step not in b:
                return _witness(parents, pair, step, "left")
            if step not in a:
                return _witness(parents, pair, step, "right")
            if a[step] == b[step]:  # Includes two terminal markers.
                continue
            successor = (frozenset(a[step]), frozenset(b[step]))
            if successor not in parents:
                parents[successor] = (pair, step)
                queue.append(successor)
    return None
