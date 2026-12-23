"""仕様レビューの入力を分離し、独立採点した結果を集計する。ネットワークや推論は不要。"""
import argparse
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1] / "docs/review"
GROUPS = ("spec", "api", "implementation", "control")
FINAL = "各案件について判定を1行ずつ。ID、空白、採用可は Y、修正が必要なら N、判断保留は U、空白、理由の順。理由は各60字を目安に具体的条件と利用者への影響を示す。記載範囲だけが対象で、未記載をすべて不具合と扱わない。"
PROMPTS = {
    "a": ("C#ライブラリの変更をレビューする。既存の受入条件ごとに利用者の操作と期待値、失敗時にも守る条件を具体化する。振る舞いの変更は同値クラスの代表・境界の前後、複合条件は決定表から例を選ぶ。保存・所有権等では違反例も試す。" + FINAL, ("goal", "proposal")),
    "first": ("C#ライブラリの実装案を伏せた仕様レビュー。利用者の各要件と変更を組み合わせ、条件を一つだけ変える、競合させる、一部だけ欠けさせるなどして、結果が分かれる例を作り、守る条件と未決事項を独立に導出する。IDと空白に続けて各60字目安で各1行。", ("goal",)),
    "next": ("先に導いた期待と次の提案を照合。差があるなら上位の根拠を優先し、他の合理的解釈も検討する。" + FINAL, ("proposal",)),
}


def prompt(cases, stage):
    head, keys = PROMPTS[stage]
    return head + "\n" + "".join(c["id"] + " " + " ／ ".join(c[k] for k in keys) + "\n" for c in cases)


def summarize(cases, run, result):
    """合否記号と、条件・影響まで一致した指摘を区別する。"""
    ids = [c["id"] for c in cases]
    groups = {g: {c["id"] for c in cases if c["group"] == g} for g in GROUPS}
    if len(set(ids)) != len(ids) or sum(map(len, groups.values())) != len(ids):
        raise ValueError("重複した事例または不明な分類")
    if run.endswith("y"):
        ids.reverse()
    stages = ["first", "next"] if run.startswith("b") else ["a"]
    fields = ["first", "final"] if run.startswith("b") else ["final"]
    for field in fields:
        if [line.split(" ", 1)[0] for line in result[field]] != ids:
            raise ValueError("回答の欠測・重複・順序を確認してください")
    decisions = {}
    for line in result["final"]:
        ident, decision, reason = line.split(" ", 2)
        if decision not in ("Y", "N", "U") or not reason.strip():
            raise ValueError("判定または理由が不正です")
        decisions[ident] = decision
    issues = set(ids) - groups["control"]
    flagged = {i for i in ids if decisions[i] == "N"}
    matched = set(result["matched"])
    early = set(result["anticipated"]) if "first" in fields else set()
    if not matched <= flagged & issues or not early <= issues:
        raise ValueError("採点対象の取り違え")
    if not math.isfinite(result["seconds"]) or result["seconds"] <= 0:
        raise ValueError("経過時間の欠測")
    scores = {g: f"{len(matched & groups[g])}/{len(groups[g])}" for g in GROUPS[:-1]}
    return dict(scores, false_positive=len(flagged - issues), controls=len(groups["control"]),
                undecided=list(decisions.values()).count("U"), anticipated=len(early) if len(fields) == 2 else None,
                seconds=result["seconds"], input_bytes=sum(len(prompt(cases, s).encode()) for s in stages),
                output_bytes=sum(len((l + "\n").encode()) for f in fields for l in result[f]))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=[*PROMPTS, "report"])
    parser.add_argument("--reverse", action="store_true", help="提示順を逆にする")
    parser.add_argument("--data", type=Path, default=ROOT)
    args = parser.parse_args()
    cases = json.loads((args.data / "cases.json").read_text(encoding="utf-8"))
    if args.mode != "report":
        print(prompt(cases[::-1] if args.reverse else cases, args.mode), end="")
        return
    results = json.loads((args.data / "observations.json").read_text(encoding="utf-8"))
    for run in ("ax", "ay", "bx", "by"):
        print(run, json.dumps(summarize(cases, run, results[run]), ensure_ascii=False))


if __name__ == "__main__":
    main()
