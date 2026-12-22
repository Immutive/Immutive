"""出力から独立した検査対象。単位は実装 × 操作 × 規模 × 変更パターン。"""
from itertools import product
from math import isfinite
from typing import NamedTuple

BASE = "StructuralView"
DIFF = (BASE, "Reflection", "CompareNETObjects", "SmartObjectDiffKit", "ObjectDiff.Net", "aqua-graphcompare")
SINGLE = (BASE, "Mapster", "Mapperly", "DeltaMapper", "Mapsicle.Audit", "JetMapper")
KEYED = (BASE, "Dictionary", "Mapster+Dictionary", "Mapperly+Dictionary", "Mapster+CompareNETObjects",
         "Newtonsoft.Json+JsonDiffPatch.Net", "System.Text.Json+SystemTextJson.JsonDiffPatch", "XmlSerializer+XMLUnit")
FOUR = (BASE, "Mapster", "Mapperly", "Mapsicle.Audit")
PATTERNS = ("none", "first", "last", "sparse", "all")
DIFF_CHECKS = ("key", "duplicate", "reorder", "mixed", "empty", "nested", "parent", "missing-null",
               "null-zero", "cell", "shape")


def cases():
    for op in ("full", "count", "any"):
        methods = DIFF if op == "full" else (*DIFF, "VisitChanges")
        yield from product((op,), (128, 1024, 4096), PATTERNS, methods)
    yield from product(("read",), (1,), ("none",), SINGLE)
    yield from product(("pair",), (1,), ("none", "last"), SINGLE)
    yield from product(("keyed",), (128, 1024), ("none", "last", "all"), KEYED)
    yield from product(("four-any", "four-full", "four-reuse"), (1,), ("none", "first", "last", "all"), FOUR)


def features():
    yield from product(("diff-" + check for check in DIFF_CHECKS), DIFF)
    yield from product(("view-selection",), (BASE, "GraphQL"))
    yield from product(("view-membership",), (BASE, *KEYED[4:7]))


class Sample(NamedTuple):
    status: str
    repeats: int = 0
    us: float = 0
    bytes: float = 0


def parse(text, target, check=False):
    """不明な失敗、重複、検査漏れ、意図しないスキップを数値に置き換えない。"""
    lines = iter(text.splitlines())
    tag, runtime, arch, cores = next(lines, "").split("\t")
    if tag != "runtime" or not runtime.startswith(target[3:] + ".") or int(cores) != 2:
        raise ValueError(f"{target} の実行環境が違います {runtime}, {arch}, {cores}")
    rows, observations = {}, {}
    for line in lines:
        values = line.split("\t")
        if values[0] == "feature":
            _, test, method, value = values
            if (test, method) in observations or not value.strip():
                raise ValueError(line)
            observations[test, method] = value
            continue
        tag, op, count, scenario, method, status, *data = values
        key = op, int(count), scenario, method
        if tag != "case" or key in rows:
            raise ValueError(line)
        if method == "aqua-graphcompare" and int(count) > 128:
            if status != "budget":
                raise ValueError(line)
        elif status == "incompatible":
            if method not in DIFF[2:]:
                raise ValueError(line)
        elif status != ("checked" if check else "ok"):
            raise ValueError(line)
        if status == "ok":
            repeats, us, allocated = data
            sample = Sample(status, int(repeats), float(us), float(allocated))
            if not (1 <= sample.repeats <= 524288 and 0 < sample.us < float("inf")
                    and isfinite(sample.bytes) and sample.bytes >= 0):
                raise ValueError(line)
            rows[key] = sample
        elif data:
            raise ValueError(line)
        else:
            rows[key] = Sample(status)
    for expected, actual in ((cases(), rows), (features(), observations)):
        mismatch = set(expected) ^ set(actual)
        if mismatch:
            raise ValueError(f"対象の不足または追加 {len(mismatch)} 件 {sorted(mismatch)[:6]}")
    return (runtime, arch), rows, observations
