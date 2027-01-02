"""Compare every completed projection with the frozen, independently decoded CIL."""
from collections import Counter, defaultdict
import hashlib
from pathlib import Path
import sys

from check_calibration import require
from check_storage_leaves import key, rows

# demand.tsv, routes.tsv, returns.tsv at the previous measurement.
PINS = {
    "known": (
        "7d5699607b3e113312b8b426f36ac39613fe127592cfdd6eff098047e5f18f8c",
        "634d4f7a63023438b99e55ac9589eb7f7c77589ba9c857b322445095458f3da6",
        "133632da041893aca8c746f13d23902a69421d9f89fd5dd191d6405c9583695a",
    ),
    "extra": (
        "bdce57a8fdd77c5afffa9d058b5d7517d67bf62713203df9bd29ce8a3e4522d9",
        "04d4c0e4037fd2841bb078b0d0c7158b8c79e5d784a41eda51211eac0f5f9867",
        "52fc202c4e711b765d79ba739cb8929c6220378b7fa0e8219c4bb53b59b67de4",
    ),
    "stored": (
        "c76415d6299f59b67396dbe233d837bbda3b66ef441c9f417097251104d87787",
        "57ffcacced0a27d89868cc73616988a3c6f8525100c0ebd5872d47493307327c",
        "2e06c831fba3cadd9eb0135e16a9868ab2e4162a7ee12b0e4da4b6543088890c",
    ),
}
KINDS = dict(direct="UnexpandedCall", member="ExternalCall", spec="ExternalCall",
             slot="VirtualCall", runtime="RuntimeBody", prefix="ConstrainedCall", indirect="IndirectCall")
LATER = dict(fixed=21016, calibration=465, validation=1331, http=991, vstest=827)
LIMITS = (256, 2000, 10000000)
EH = "Exception handlers in entry body"
OTHER = "Expected an ordinary managed IL body"


def projection(route, returns, bit):
    if int(route["local"]) & bit:
        return "?"
    sites = []
    for item in filter(None, returns["first"].split(",")):
        offset, _, kind, token, mask = item.split(":")
        if int(mask) & bit:
            sites.append((int(offset), f"{offset}:{KINDS[kind]}:{token}"))
    require(bool(sites) == bool(int(route["across"]) & bit), route)
    return ",".join(s for _, s in sorted(sites)) or "absent"


def reference(demand, routes, returns):
    expected = {}
    previous = set()
    for group, pins in PINS.items():
        paths = demand / group / "demand.tsv", routes / (group + ".tsv"), returns / (group + ".tsv")
        for path, sha in zip(paths, pins, strict=True):
            with path.open("rb") as f:
                require(hashlib.file_digest(f, "sha256").hexdigest() == sha, path)
        for a, b in zip(rows(paths[1]), rows(paths[2]), strict=True):
            k = key(a)
            require(k == key(b) and k not in expected, k)
            expected[k] = None if a["eh"] == "1" else (projection(a, b, 1), projection(a, b, 2))
        for r in rows(paths[0]):
            if (r["group"] != "control" and r["limit"] == "2000" and r["result"] == "Unknown"
                    and r["body"] != "Proved" and int(r["cuts"]) >= 0):
                k = key(r)
                bit = {"read": 0, "write": 1}[r["property"]]
                if expected[k] and expected[k][bit] not in ("?", "absent"):
                    previous.add((k, bit))
    require(len(expected) == 72608 and Counter(k[0] for k, _ in previous) == LATER, len(previous))
    return expected, previous


def measure(flow, *inputs):
    expected, previous = reference(*inputs)
    counts = defaultdict(Counter)
    seen = {n: set() for n in LIMITS}
    costs = {}
    for r in rows(flow):
        k = key(r)
        limit = int(r["limit"])
        require(k in expected and k not in seen[limit], r)
        seen[limit].add(k)
        c = counts[k[0], limit]
        reason = r["reason"]
        cost = int(r["work"]) + int(r["extra"])
        require((cost > limit) == (reason == "Work limit"), r)
        actual = r["read"], r["write"]
        c[reason] += 1
        if reason != "complete":
            require(actual == ("-", "-") and k not in costs, r)
            require(reason in (EH, OTHER) or reason == "Work limit" and limit != LIMITS[-1], r)
            require((reason != EH or expected[k] is None) and
                    (reason != OTHER or k[1:] in [("Microsoft.CodeAnalysis", "06001F5D"),
                                                 ("Microsoft.CodeAnalysis", "06001F5E")]), r)
            continue
        require(expected[k] == actual and costs.setdefault(k, cost) == cost, (r, expected[k]))
        for bit, answer in enumerate(actual):
            c[answer if answer in ("absent", "?") else "sites"] += 1
            c["later"] += (k, bit) in previous
    for n in LIMITS:
        require(seen[n] == expected.keys(), n)
        for g in LATER:
            c = counts[g, n]
            require(n != LIMITS[-1] or c["later"] == LATER[g], c)
            print(g, n, dict(c))


if __name__ == "__main__":
    measure(*(Path(p) for p in sys.argv[1:]))
