"""Rebuild the self-contained comparison, optionally collecting fresh Lab measurements."""
import argparse
import csv
import json
import re
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parent
GROUPS = ["Ledger", "Lean", "Smart", "Nop", "Noda"]
MODES = {"plain": "通常", "all": "直前1件", "table": "16枠", "select": "選別"}
TASKS = {
    "OptionLookup": ("オプションの検索", "既存の LookupOption を実行します。90文字の共通部分を持つキーを比較し、初回以外でその比較だけを省けるか調べます。"),
    "Equal": ("キーの文字比較だけ", "ハイフンと下線を同一視する IsEq を直接呼びます。上の検索処理の内側にあるループです。"),
    "Account": ("口座名の末尾判定", "同じ文字列を渡し続けます。元々軽い判定で、結果の保存が割に合うかを見ます。"),
    "FirstLine": ("先頭の1行を取得", "毎回違う文字列を渡します。生成した3方式は全行を分割する代わりに先頭の区切りを探します。キャッシュは使いません。"),
    "Decimal": ("金額を decimal に変換", "直前1件と16枠は同じ参照か、選別は文字列の中身が同じかを調べます。「同じ内容・別の参照」は同じ金額を表す256個の文字列を順番に渡します。"),
    "Double": ("文字列を double に変換", "同じ参照を渡す場合と、金額を順番に変える場合です。選別では元の変換を残します。"),
    "Tax": ("税込・税抜額から税率を計算", "税抜額を固定し、税込額を変えます。16枠では最初の引数で格納先を決めるため、8種類でも衝突することがあります。"),
    "Clamp": ("整数を範囲内に収める", "最小値は1、最大値は99。元の比較は数命令で済みます。キャッシュが当たっても速いとは限りません。"),
    "Hours": ("配信の待ち時間を時間単位に変換", "5日を何時間と扱うか判定します。単純な分岐と掛け算に対する費用を見ます。"),
    "Attribute": ("商品の選択肢が必要か", "同じ商品属性の表示順か入力形式を編集します。生成コードが読み直すのは判定に使う入力形式のIDと null の判定だけです。同時変更は対象外です。"),
    "Combination": ("商品属性を組み合わせられないか", "入力形式を変更します。元のメソッドが別の判定メソッドを呼ぶため、2段の再利用費用が発生し得ます。"),
    "Week": ("曜日の変換", "曜日を ISO の番号に変換します。7曜日を順に渡せば16枠にすべて収まります。"),
    "Ticks": ("日数と時刻を合算", "日数と日の中の時刻を .NET の tick 数に変換します。時刻は固定し、日数を切り替えます。"),
}
LABELS = {"repeat": "同じ入力", "cycle8": "8種類を循環", "change": "毎回変更", "unrelated": "表示順だけ変更",
          "newRef": "同じ内容・別の参照", "1KiB": "約1,000文字・改行あり", "short": "改行なし"}
COLUMNS = "group case mode ns p25 p75 bytes firstBytes slotBytes strings chars emptyNs hits".split()


def collect(folder, path):
    rows = []
    for group in GROUPS:
        with (folder / (group + ".tsv")).open() as f:
            census = list(csv.DictReader(f, delimiter="\t"))
        policy = Counter(x["policy"] for x in census)
        available = [x for x in census if x["policy"] in ("scalar", "success", "invariant", "loop", "first", "snapshot")]
        calls = [int(x["calls"]) for x in available if int(x["calls"])]
        print(group, len(census), len(available), len(calls), sum(calls), dict(policy))
        for mode in MODES:
            root = folder / (group + "-" + mode)
            hits = dict(item.split("=") for item in root.with_suffix(".hits").read_text().split())
            with root.with_suffix(".csv").open() as f:
                for row in csv.DictReader(f):
                    rows.append(dict(row, group=group, mode=mode, hits=hits.pop(row["case"])))
            if hits:
                raise ValueError(hits)
    with path.open("w", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=COLUMNS, lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def edit_measurements(path):
    groups = {}
    for line in path.read_text().splitlines():
        if line.startswith("ImmutableList "):
            batch = groups[line.split()[1]] = {}
        elif line.startswith("Cart session object"):
            batch["session"] = int(line.split()[3])
        elif item := re.fullmatch(r"(.+?) +([0-9,.]+) ns +([0-9.]+) B/op", line):
            batch[item[1]] = dict(ns=float(item[2].replace(",", "")), bytes=float(item[3]))
    if set(groups) != {"16", "1000000"}:
        raise ValueError("Run Delta with --bench and LC_ALL=C")
    return groups


def render(path, target, delta):
    data = {}
    cases = {}
    with path.open() as f:
        for row in csv.DictReader(f):
            task, scenario = row["case"].split("/")
            label, detail = TASKS[task]
            entry = data.setdefault(task, dict(group=row["group"], label=label, detail=detail, workloads=[]))
            if row["case"] not in cases:
                title = "入力形式を変更" if task in ("Attribute","Combination") and scenario == "change" else LABELS[scenario]
                cases[row["case"]] = dict(label=title, modes=[])
                entry["workloads"].append(cases[row["case"]])
            cases[row["case"]]["modes"].append(dict(name=MODES[row["mode"]], **{k: float(row[k]) for k in COLUMNS[3:]}))
    if set(data) != set(TASKS) or any([m["name"] for m in c["modes"]] != list(MODES.values()) for c in cases.values()):
        raise ValueError("Missing or incorrectly ordered measurement")
    template = (ROOT / "Results.html").read_text(encoding="utf-8")
    payload = json.dumps(list(data.values()), ensure_ascii=False, separators=(",",":"), allow_nan=False)
    template = template.replace("/*EDITS*/null", json.dumps(edit_measurements(delta), allow_nan=False))
    target.write_text(template.replace("/*DATA*/null", payload), encoding="utf-8")
    print(len(data), "methods,", len(cases), "scenarios")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("html", type=Path)
    parser.add_argument("--collect", type=Path, help="Lab output directory")
    parser.add_argument("--delta", type=Path, default=ROOT / "delta.txt")
    parser.add_argument("--csv", type=Path, default=ROOT / "measurements.csv")
    args = parser.parse_args()
    if args.collect:
        collect(args.collect, args.csv)
    render(args.csv, args.html, args.delta)
