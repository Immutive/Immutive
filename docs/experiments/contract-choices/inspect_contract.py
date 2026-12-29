"""Reachable choices, shortest access paths and concrete replays."""

from collections import defaultdict, deque
from itertools import combinations
from traces import distinguish


def label(model, edge):
    return tuple(model["domains"][d][i]["label"] for d, i in zip((0, 1, 0, 2, 3), edge))


def access(initial, edges):
    paths = {initial: []}
    queue = deque([initial])
    while queue:
        s = queue.popleft()
        for edge in edges:
            n = edge[2]
            if edge[0] == s and n not in paths:
                paths[n] = paths[s] + [edge]
                queue.append(n)
    return paths


def valid_path(model, path):
    current = model["initial"]
    enabled = set(map(tuple, model["enabled"]))
    edges = set(map(tuple, model["edges"]))
    for i, row in enumerate(path):
        s, q, n, y, e = row
        if s != current or not 0 <= q < len(model["domains"][1]):
            return False
        if n is None:
            marker = -2 if (s, q) in enabled else -1
            return (i == len(path) - 1 and y == e == marker and
                    not any(edge[:2] == (s, q) for edge in edges))
        if tuple(row) not in edges or (s, q) not in enabled:
            return False
        current = n
    return True


def replay(start, witness, exclusive, enabled, graph):
    # Track a full path for each possible destination, never just the first edge.
    paths = {start: []}
    for i, (q, y, e) in enumerate(witness):
        last = i == len(witness) - 1
        matches = {}
        other = []
        for s, path in paths.items():
            terminal = -2 if (s, q) in enabled else -1
            for edge in graph[s, q] or [(s, q, None, terminal, terminal)]:
                if edge[3:] == (y, e):
                    matches.setdefault(edge[2], path + [edge])
                else:
                    other.append(path + [edge])
        if last and not exclusive:
            if matches or not other:
                raise ValueError("suffix did not separate these alternatives")
            return other[0]
        if not matches or (not last and None in matches):
            raise ValueError("invalid witness prefix")
        paths = matches
    return next(iter(paths.values()))


def inspect(model, allow=frozenset(), budget=4096):
    edges = sorted(map(tuple, model["edges"]))
    enabled = set(map(tuple, model["enabled"]))
    paths = access(model["initial"], edges)
    graph = defaultdict(list)
    for edge in edges:
        graph[edge[:2]].append(edge)

    result = {"reachable": len(paths), "enabled": 0, "unique": 0,
              "multiple": 0, "gaps": [], "choices": []}
    for s, q in sorted(enabled, key=lambda p: (len(paths.get(p[0], ())), p)):
        if s not in paths:
            continue
        result["enabled"] += 1
        options = graph[s, q]
        if not options:
            result["gaps"].append({"prefix": paths[s], "input": (s, q)})
        elif len(options) == 1:
            result["unique"] += 1
        else:
            result["multiple"] += 1

        for a, b in combinations(options, 2):
            left, right = [a], [b]
            exclusive = None
            if a[3:] != b[3:]:
                key = (model["name"], frozenset((label(model, a), label(model, b))))
                kind = "permitted" if key in allow else "immediate"
            else:
                try:
                    diff = distinguish(model, a[2], b[2], budget)
                except OverflowError:
                    kind = "unknown"
                else:
                    kind = "internal" if diff is None else "later"
                    if diff is not None:
                        exclusive = diff["side"]
                        for side, path in (("left", left), ("right", right)):
                            path += replay(path[0][2], diff["trace"], diff["side"] == side, enabled, graph)
            result["choices"].append({"kind": kind, "prefix": paths[s], "left": left, "right": right,
                                      "exclusive": exclusive})

    result["status"] = ("vacuous" if not result["enabled"] else
                        "unknown" if any(w["kind"] == "unknown" for w in result["choices"]) else
                        "classified")
    return result
