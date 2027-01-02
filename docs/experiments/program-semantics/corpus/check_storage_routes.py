"""Maximum further answers from local positive evidence under fixed summary answers."""

from collections import Counter, defaultdict
import hashlib
from pathlib import Path
import sys

from check_calibration import require
from check_storage_bounds import pins
from check_storage_leaves import key, rows

digests = {
    "known": "634d4f7a63023438b99e55ac9589eb7f7c77589ba9c857b322445095458f3da6",
    "extra": "04d4c0e4037fd2841bb078b0d0c7158b8c79e5d784a41eda51211eac0f5f9867",
    "stored": "57ffcacced0a27d89868cc73616988a3c6f8525100c0ebd5872d47493307327c",
}


def compare(folder, demand, graph):
    with demand.open("rb") as stream:
        require(hashlib.file_digest(stream, "sha256").hexdigest() == pins[folder][4], demand)
    with graph.open("rb") as stream:
        require(hashlib.file_digest(stream, "sha256").hexdigest() == digests[folder], graph)
    route = {}
    for e in rows(graph):
        k = key(e)
        require(k not in route and e["eh"] in ("0", "1"), k)
        masks = [int(e[m]) for m in ("linear", "local", "across", "all")]
        require(all(0 <= m <= 3 for m in masks), e)
        require(all(a | b == b for a, b in zip(masks, masks[1:])), e)
        require(e["eh"] == "0" or len(set(masks)) == 1, e)
        sites = {}
        found = 0
        for site in filter(None, e["sites"].split(",")):
            pos, access = map(int, site.split(":"))
            require(pos >= 0 and pos not in sites and access in (1, 2, 3), e)
            sites[pos] = access
            found |= access
        require(found == masks[0], e)
        e["sites"] = sites
        route[k] = e
    table = defaultdict(Counter)
    seen = set()
    for r in rows(demand):
        if r["group"] == "control" or r["limit"] != "2000":
            continue
        k = key(r)
        q = r["property"]
        require((k, q) not in seen and k in route, (k, q))
        seen.add((k, q))
        e = route[k]
        bit = {"read": 1, "write": 2}[q]
        local = int(e["local"]) & bit
        complete = int(r["cuts"]) >= 0
        if complete:
            require((r["body"] == "Unknown") == bool(int(e["all"]) & bit), (e, r))
        if r["result"] == "Refuted":
            require(e["sites"][int(r["offset"])] & bit and local, (e, r))
        for prop in (q, "both"):
            c = table[k[0], prop]
            c["n"] += 1
            c["hit"] += r["result"] == "Refuted"
            if r["result"] != "Unknown" or r["body"] == "Proved":
                c["U"] += 1
                continue
            if not complete:
                c["unavailable"] += 1
            elif e["eh"] == "1":
                c["eh"] += 1
            elif int(e["linear"]) & bit:
                c["linear"] += 1
            elif local:
                c["branch"] += 1
            elif int(e["across"]) & bit:
                c["later"] += 1
            else:
                c["dead"] += 1
            if complete and local:
                c["stopped-entry"] += "direct-entry" in r["search"]
                c["opposite"] += r["search"] == "found"
    require(len(seen) == 2 * len(route), "Changed cohort")
    return table


def report(table):
    keys = "n U hit linear branch eh later dead unavailable stopped-entry opposite".split()
    print("group property", *keys, "linear% local% across% missingLocal80 missingLocal95")
    for (g, q), c in sorted(table.items()):
        first = c["U"] + c["linear"] + c["eh"]
        local = first + c["branch"]
        across = local + c["later"]
        require(across + c["dead"] + c["unavailable"] == c["n"], c)
        print(
            g,
            q,
            *(c[k] for k in keys),
            *(round(100 * n / c["n"], 2) for n in (first, local, across)),
            *(max(0, (c["n"] * p + 99) // 100 - local) for p in (80, 95)),
        )


if __name__ == "__main__":
    _, folder, output, graph = sys.argv
    report(compare(folder, Path(output) / "demand.tsv", Path(graph)))
