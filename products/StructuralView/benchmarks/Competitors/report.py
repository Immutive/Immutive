"""計測の記録を再検査し、同じ条件の基準と対にして集計する。"""
from collections import Counter
from hashlib import sha256
import json
from statistics import median
from typing import NamedTuple

from matrix import BASE, DIFF, cases, features, parse

TARGETS = ("net10.0", "net11.0")
ORDERS = ("forward", "reverse") * 2
EXAMPLES = {
    ("full", 128, "sparse"): "明細 128 件のうち 13 件の単価を変更し、全差分を取得",
    ("full", 1024, "sparse"): "明細 1,024 件のうち 103 件の単価を変更し、全差分を取得",
    ("count", 1024, "sparse"): "同じ 103 件の変更を数える",
    ("any", 1024, "first"): "先頭の単価だけが変わったときに変更の有無を調べる",
    ("any", 1024, "last"): "末尾の単価だけが変わったときに変更の有無を調べる",
    ("read", 1, "none"): "数量と単価から金額を一つ取得",
    ("pair", 1, "last"): "金額が 40 から 42 に変わったことを取得",
    ("keyed", 1024, "last"): "1,024 件の金額を計算し、末尾の変更の ID と新旧値を取得",
    ("four-any", 1, "first"): "計算した 4 項目の先頭だけに変更があるときの有無判定",
    ("four-full", 1, "all"): "計算した 4 項目の変更内容をすべて取得",
    ("four-reuse", 1, "all"): "取得済みの同じ 4 件の変更を再び読む",
}


class Result(NamedTuple):
    status: str
    us: float | None = None
    low: float | None = None
    high: float | None = None
    allocated: float | None = None


def summarize(samples):
    statuses = {row.status for row in samples}
    if len(statuses) != 1:
        raise ValueError("実行ごとに測定対象が変わりました。")
    if samples[0].status != "ok":
        return Result(samples[0].status)
    times = [row.us for row in samples]
    return Result("ok", median(times), min(times), max(times), median(row.bytes for row in samples))


def read_runs(directory, info, target):
    runs = []
    for index, order in enumerate(ORDERS, 1):
        name = f"{target}-{index}.tsv"
        data = (directory / "raw" / name).read_bytes()
        if info["logs"][name] != sha256(data).hexdigest():
            raise ValueError(f"測定記録が変わりました {name}")
        env, rows, observations = parse(data.decode(), target)
        timed = [key for key, row in rows.items() if row.status == "ok"]
        if runs:
            if env != machine or observations != probes:
                raise ValueError(f"環境または観察結果が一致しません {name}")
            if timed != (forward if order == "forward" else forward[::-1]):
                raise ValueError(f"実行順か対象の不一致 {name}")
        else:
            machine, probes, forward = env, observations, timed
        runs.append(rows)
    return machine, {key: summarize([run[key] for run in runs]) for key in cases()}, probes


def metrics(row, base):
    if row.status != "ok":
        return ("NA",) * 6
    return (f"{row.us:.6f}", f"{row.low:.6f}", f"{row.high:.6f}", f"{row.us / base.us:.6f}",
            f"{row.allocated:.3f}", f"{row.allocated / base.allocated:.6f}" if base.allocated else "NA")


def display(row, base):
    if row.status != "ok":
        return [row.status, "—"]
    def value(n, ref, digits):
        ratio = f"{n / ref:.3g}×" if ref else "—"
        return f"{n:,.{digits}f} ({ratio})"
    return [value(row.us, base.us, 4 if row.us < 1 else 2), value(row.allocated, base.allocated, 0)]


def table(headers, rows):
    def line(items):
        return "| " + " | ".join(str(x).replace("|", "\\|") for x in items) + " |"
    return [line(headers), line(["---"] + ["---:"] * (len(headers) - 1)), *map(line, rows), ""]


def render(directory):
    info = json.loads((directory / "run.json").read_text(encoding="utf-8"))
    sha = info["commit"]
    link = f"https://github.com/Immutive/StructuralView/tree/{sha}"
    intro = [
        f"# 注文の差分と計算項目の比較　{info['timestamp'][:10]}", "",
        f"StructuralView {info['version']}（[測定したコミット {sha[:12]}]({link})）／ "
        "[全条件の数値](measurements.tsv) ／ [機能の観察結果](features.tsv) ／ "
        "[実行環境と依存の版](run.json) ／ [実行別の記録](raw/) ／ "
        f"[測定手順と実装の違い]({link}/benchmarks/Competitors)", "",
        f"{info['cpu']}、{info['system']} {info['kernel']}、SDK {info['sdk']}。"
        "Release ビルド、.NET のプロセッサ数 2、階層型コンパイル無効。", ""]
    results, observations, totals, excluded = {}, {}, [], []
    measures = ["runtime\toperation\tsize\tscenario\tmethod\tstatus\tmedian_us\tmin_us\tmax_us\ttime_ratio\tB_per_op\tallocation_ratio"]
    checks = ["runtime\ttest\tmethod\tobservation"]
    for target in TARGETS:
        (runtime, arch), rows, probes = read_runs(directory, info, target)
        results[target], observations[target] = rows, probes
        counts = Counter(row.status for row in rows.values())
        totals.append([f".NET {runtime} {arch}", counts["ok"], counts["budget"], counts["incompatible"], len(probes)])
        for (op, n, pattern, method), row in rows.items():
            base = rows[op, n, pattern, BASE]
            measures.append("\t".join([runtime, op, str(n), pattern, method, row.status, *metrics(row, base)]))
            if row.status == "incompatible":
                excluded.append(f"- {runtime} / {op} / {n} / {pattern} / {method}")
        for key in features():
            checks.append("\t".join([runtime, *key, probes[key]]))
    lines = intro + table(["ランタイム", "計測", "資源上限", "結果不一致", "機能検査"], totals)
    lines += ["1 条件は操作・件数・変更パターン・実装の組です。aqua-graphcompare は 128 件まで測定し、"
              "1,024 件と 4,096 件は資源上限（`budget`）で省きました。", ""]
    if excluded:
        lines += ["次の条件では同じ答えを確認できず、倍率を出していません。", "", *excluded, ""]
    lines += ["## 時間と割り当て量", "",
              "各セルは 1 操作あたりの値、括弧内は同じ表・同じランタイムの StructuralView に対する倍率です。"
              "1 より小さいほど時間が短いか割り当てが少なく、基準が 0 の倍率は「—」です。", "",
              "準備後の 7 標本の中央値を、実装の順序を交互に変えた 4 プロセスで測り、さらに中央値を取ります。"
              "倍率はその中央値同士の比です。小さな差は全条件表の最小・最大値も確認してください。"
              "B は現在のスレッドでの割り当て量です。", ""]
    for condition, title in EXAMPLES.items():
        examples = []
        for key in cases():
            if key[:3] == condition:
                cells = [key[-1]]
                for rows in results.values():
                    cells += display(rows[key], rows[(*condition, BASE)])
                examples.append(cells)
        lines += [f"### {title}", ""]
        lines += table(["実装", ".NET 10 µs", "B", ".NET 11 µs", "B"], examples)
    lines += ["## 通知の違い", "",
              "設定ごとに返った件数と例外名です。並べ替えと追加・削除などを同時に行うと、通知の粒度が変わります。"
              "この表の入力は計時から外しました。", ""]
    for target, probes in observations.items():
        same = observations[TARGETS[0]] == observations[TARGETS[1]]
        if same and target == TARGETS[1]:
            break
        lines += ["両ランタイムで同じ結果でした。" if same else f"### {target}", ""]
        for headers, tests in [
                (["重複キー", "順序変更", "複合変更", "空から追加", "子の値", "子の追加"],
                 ["duplicate", "reorder", "mixed", "empty", "nested", "parent"]),
                (["辞書の欠損 → null", "null → 0", "矩形配列の値", "矩形配列の形状"],
                 ["missing-null", "null-zero", "cell", "shape"])]:
            lines += table(["実装", *headers], [[method, *(probes["diff-" + t, method] for t in tests)]
                                             for method in DIFF])
        lines += table(["確認した操作", "実装", "観察結果"],
                       [["選択" if test == "view-selection" else "一覧", method, probes[test, method]]
                        for test, method in features() if test.startswith("view-")])
    lines += ["## 比較に使ったパッケージ", ""]
    lines += table(["NuGet パッケージ", "版"], [[f"[{name}](https://www.nuget.org/packages/{name}/{ver})", ver]
                                                  for name, ver in info["packages"].items()])
    return {"README.md": "\n".join(lines), "measurements.tsv": "\n".join(measures) + "\n",
            "features.tsv": "\n".join(checks) + "\n"}
