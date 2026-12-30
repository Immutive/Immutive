"""Render one complete run or a runtime/build file pair as Markdown."""
import csv
from pathlib import Path
from statistics import median
import sys


def row(*fields):
    print("|", " | ".join(map(str, fields)), "|")


def table(*columns):
    print()
    row(*columns)
    row(*(["---"] * len(columns)))


def spread(values):
    low, high = min(values), max(values)
    value = f"{median(values):,.2f}"
    return value if low == high else f"{value} ({low:,.2f}–{high:,.2f})"


def paired(auto, control):
    # Only equal operation counts give the same edited positions and replacement values.
    ratios = [a[1] / b[1] for a, b in zip(auto, control, strict=True) if a[0] == b[0]]
    count = f"{len(ratios)}/{len(auto)}"
    if not ratios:
        return f"{count} —"
    if max(ratios) < 1:
        label = "短縮"
    elif min(ratios) > 1:
        label = "増加"
    else:
        label = "同じ" if min(ratios) == max(ratios) else "混在"
    return f"{count} {label} {median(ratios):.4g}"


runtime, heap, builds = {}, {}, {}
header = None
modes = ("ordinary", "auto", "hand", "off")
for name in sys.argv[1:] or ["costs.csv"]:
    with Path(name).open(encoding="utf-8-sig") as file:
        info = file.readline().strip()
        if not info.startswith("# sdk=") or "quick=False" not in info or header not in (None, info):
            sys.exit(f"{name}: expected matching SDK and package, full measurements only")
        header = info
        for trial, mode, kind, *data in csv.reader(file):
            if mode == "explain":
                continue
            if kind == "time":
                op, n, count, ns, alloc, g0, g1, g2 = data
                target = runtime.setdefault((op, n), {})
                measurement = (int(count), float(ns), float(alloc))
            elif kind == "cold":
                n, ns, alloc = data
                target = runtime.setdefault(("Cold", n), {})
                measurement = (1, float(ns), float(alloc))
            elif kind == "heap":
                target = heap.setdefault(data[0], {})
                measurement = tuple(map(int, data[1:]))
            elif kind == "build":
                n, phase, ms, files, size, dll, opt, analyzer, generator = data
                target = builds.setdefault((phase, n), {})
                measurement = (1, float(ms), files, size, dll, opt, analyzer, generator)
            else:
                sys.exit(f"Unexpected row kind {kind}")
            key = (int(trial), mode)
            if key in target:
                sys.exit(f"Duplicate {kind} result for {key}")
            target[key] = measurement


def trials(groups, expected):
    rounds = sorted({i for group in groups.values() for i, _ in group})
    for key, group in groups.items():
        if set(group) != {(i, m) for i in rounds for m in expected}:
            sys.exit(f"Incomplete comparison: {key}")
    print(f"\n{len(rounds)} 組。中央値（最小–最大）を示す。")
    return rounds


if not runtime and not builds:
    sys.exit("No measured costs")
print(f"`{header[2:]}`")
if runtime:
    rounds = trials(runtime | heap, modes)
    timings = {key: [[group[i, m] for i in rounds] for m in modes] for key, group in runtime.items()}
    print("実行時間は ns/回、斜線の後は割当 B/回の中央値。Cold は初回、Parallel2 は2スレッド合計の1操作当たり。")
    table("処理", "行数", *modes)
    for (op, n), times in timings.items():
        row(op, n, *(f"{spread([v[1] for v in values])} / {median(v[2] for v in values):g}" for values in times))

    print("\n逐次処理は時間で打ち切るため、操作数が異なると編集箇所や GC の機会も異なる。"
          "同じ組で操作数が一致した場合だけ時間比を求める。"
          "末尾2列は一致組数/全組数、各組の増減、時間比の中央値。1未満で自動版が短い。"
          "一致なし（—）の行では倍率を示さない。偶然一致した部分集合だけでは一般化できない。")
    table("処理", "行数", *modes, "auto / ordinary", "auto / hand")
    for (op, n), series in timings.items():
        ordinary, auto, hand, off = series
        row(op, n, *(", ".join(str(v[0]) for v in values) for values in series),
            paired(auto, ordinary), paired(auto, hand))

    print("\n管理ヒープ全体の B。サンプル数と生存数は全組の合計。")
    table("方式", "編集回数/回", "前", "1回目後", "2回目後", "生存版数/標本")
    for batch, group in heap.items():
        for mode in modes:
            before, first, last, samples, alive = zip(*(group[i, mode] for i in rounds), strict=True)
            row(mode, batch, spread(before), spread(first), spread(last), f"{sum(alive)}/{sum(samples)}")

if builds:
    rounds = trials(builds, ("ordinary", "auto", "off"))
    print("壁時計は ms。生成量・利用側 DLL は B。コンパイラー報告は各組の秒数、空欄は未報告。")
    table("工程", "型数", "方式", "時間", "生成数", "生成量", "DLL", "Optimize", "全 Analyzer", "全生成器", "auto / ordinary")
    for (phase, n), group in builds.items():
        ordinary = [group[i, "ordinary"] for i in rounds]
        for mode in ("ordinary", "auto", "off"):
            results = [group[i, mode] for i in rounds]
            columns = list(zip(*results, strict=True))
            row(phase, n, mode, spread(columns[1]), *(", ".join(dict.fromkeys(v)) for v in columns[2:5]),
                *(", ".join(v) if any(v) else "" for v in columns[5:]),
                paired(results, ordinary) if mode == "auto" else "")
