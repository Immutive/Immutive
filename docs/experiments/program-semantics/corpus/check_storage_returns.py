"""Return-site disjunctions are necessary for later events in this activation only."""

from collections import Counter, defaultdict
import hashlib
from pathlib import Path
import sys

from check_calibration import require
from check_netstandard import PE, digest
from check_storage_bounds import pins
from check_storage_leaves import key, rows
from check_storage_routes import digests

prior = {"fixed": 21016, "calibration": 465, "validation": 1331, "http": 991, "vstest": 827}
returned = {
    "known": "133632da041893aca8c746f13d23902a69421d9f89fd5dd191d6405c9583695a",
    "extra": "52fc202c4e711b765d79ba739cb8929c6220378b7fa0e8219c4bb53b59b67de4",
    "stored": "2e06c831fba3cadd9eb0135e16a9868ab2e4162a7ee12b0e4da4b6543088890c",
}


def facts(path, original):
    result = {}
    for r, e in zip(rows(path), rows(original), strict=True):
        k = key(r)
        require(k == key(e) and k not in result, k)
        local, across = int(e["local"]), int(e["across"])
        if e["eh"] == "1":
            require(r["direct"] == r["first"] == "-", k)
            result[k] = local, local, {}
            continue
        direct = int(r["direct"])
        require(local | direct == direct and direct | across == across, k)
        calls = {}
        mask = 0
        for item in filter(None, r["first"].split(",")):
            offset, op, kind, token, bits = item.split(":")
            i, b = int(offset), int(bits)
            require(i >= 0 and i not in calls and 0 < b < 4 and not b & local, (k, item))
            require(op in ("call", "callvirt", "calli", "newobj"), item)
            if kind in ("direct", "slot", "runtime"):
                require(token.startswith("06") and op != "calli", item)
                require(kind != "slot" or op == "callvirt", item)
            elif kind in ("member", "spec", "indirect"):
                require(token.startswith({"member": "0A", "spec": "2B", "indirect": "11"}[kind]), item)
            else:
                require(kind == "prefix", item)
            mask |= b
            calls[i] = op, kind, token, b
        require(mask | local == across, k)
        result[k] = local, direct, calls
    return result


def check_disjoint(sdk, methods):
    """Post-hoc regression. Cross-check the disjoint rows against the original bytes."""
    image = (sdk / "Sdks/Microsoft.NET.Sdk/tools/net472/Newtonsoft.Json.dll").read_bytes()
    require(digest(image) == "71afba71b71feccc0ac3fd965307a9aa26e2c7a956a6afc4245349acbcadef85", sdk)
    pe = PE(image)
    m = pe.row(6, 0x4A8)
    require(pe.text(m[3]) == "WriteDateTimeString", m)
    start = pe.raw(m[0])
    require(image[start] & 0x0B == 3, "Expected fat header without extra sections")
    n = int.from_bytes(image[start + 4 : start + 8], "little")
    start += 4 * (image[start + 1] >> 4)
    code = image[start : start + n]
    require(digest(code) == "c3b1cbb7068c074d1b5e45f4362b428b84fe79595054f0a25489f54c9b60fb16", "CIL")
    # bne.un at 5 branches to 182. The fallthrough calls get_HasValue at 15,
    # can read MaxValue/MinValue and jumps at 180 to 249, past the store.
    # The other arm starts with the arguments to WriteDefaultIsoDate and can
    # take the beq.s at 194 to 240, then stelem.i2 at 248.
    for offset, expected in (
        (5, "40ac000000"),
        (15, "289b01000a"),
        (113, "7e8002000a"),
        (126, "7e8202000a"),
        (180, "2b43"),
        (185, "28a9040006"),
        (194, "2e2c"),
        (248, "9d062a"),
    ):
        require(code.startswith(bytes.fromhex(expected), offset), offset)
    member = pe.row(10, 0x19B)
    require(pe.text(member[1]) == "get_HasValue" and member[0] % 8 == 4, member)
    require(pe.blob(pe.row(27, member[0] // 8)[0]).hex() == "15117d0111809d", member)
    require([pe.text(pe.row(1, i)[1]) for i in (31, 39)] == ["Nullable`1", "TimeSpan"], member)
    require(pe.text(pe.row(6, 0x4A9)[3]) == "WriteDefaultIsoDate", m)
    require([pe.text(pe.row(10, i)[1]) for i in (0x280, 0x282)] == ["MaxValue", "MinValue"], m)
    k = ("fixed", "Newtonsoft.Json", "060004A8")
    require(
        methods[k] == (0, 2, {15: ("call", "member", "0A00019B", 1), 185: ("call", "direct", "060004A9", 2)}),
        k,
    )


def measure(group, answers, graph, path, sdk):
    for p, sha in ((graph, digests[group]), (answers, pins[group][4]), (path, returned[group])):
        with p.open("rb") as f:
            require(hashlib.file_digest(f, "sha256").hexdigest() == sha, p)
    methods = facts(path, graph)
    if group == "known":
        check_disjoint(sdk, methods)
    stats = defaultdict(Counter)
    sets = defaultdict(dict)
    tokens = defaultdict(Counter)
    sites = defaultdict(Counter)
    seen = set()
    for r in rows(answers):
        if r["group"] == "control" or r["limit"] != "2000":
            continue
        g, image, method = k = key(r)
        q = r["property"]
        bit = {"read": 1, "write": 2}[q]
        require((k, q) not in seen and k in methods, r)
        seen.add((k, q))
        local, direct, calls = methods[k]
        c = stats[g]
        c["n"] += 1
        if r["result"] != "Unknown" or r["body"] == "Proved" or int(r["cuts"]) >= 0 and local & bit:
            c["upper"] += 1
            continue
        if int(r["cuts"]) < 0:
            c["incomplete"] += 1
            continue
        relevant = frozenset(i for i, v in calls.items() if v[3] & bit)
        require(relevant, k)
        sets[k][q] = relevant
        c["later"] += 1
        c["edges"] += len(relevant)
        c["multi" if len(relevant) > 1 else "single"] += 1
        kinds = {calls[i][1] for i in relevant}
        first = "direct" in kinds
        require(not direct & bit or first, (k, relevant))
        c["firstDirect"] += first
        c["directOnly"] += bool(direct & bit)
        c["first-" + (next(iter(kinds)) if len(kinds) == 1 else "mixed")] += 1
        for i in relevant:
            sites[g][image, method, i] += 1
        for token in {calls[i][2] for i in relevant}:
            tokens[g][image, token] += 1
    require(len(seen) == len(methods) * 2, group)
    for (g, image, method), pair in sets.items():
        c = stats[g]
        c["entries"] += 1
        if len(pair) == 2:
            c["paired"] += 1
            c["equal"] += pair["read"] == pair["write"]
            c["overlap"] += bool(pair["read"] & pair["write"])
            if not pair["read"] & pair["write"]:
                print("disjoint", g, image, method, sorted(pair["read"]), sorted(pair["write"]))
    for g, c in sorted(stats.items()):
        require(c["later"] == prior[g] == c["entries"] + c["paired"], g)
        require(c["n"] == c["upper"] + c["incomplete"] + c["later"], c)
        require(c["edges"] == sum(sites[g].values()) and max(sites[g].values()) <= 2, g)
        require(sum(v for k, v in c.items() if k.startswith("first-")) == c["later"], g)
        ceiling = c["upper"] + c["directOnly"]
        need = [max(0, (c["n"] * p + 99) // 100 - ceiling) for p in (80, 95)]
        print(g, dict(sorted(c.items())))
        print(
            "distinct-sites",
            len(sites[g]),
            "distinct-operands",
            len(tokens[g]),
            "top",
            tokens[g].most_common(1),
        )
        print("direct", ceiling, round(100 * ceiling / c["n"], 2), "missing80/95", *need)


if __name__ == "__main__":
    _, group, answers, graph, path, sdk = sys.argv
    measure(group, Path(answers) / "demand.tsv", Path(graph), Path(path), Path(sdk))
