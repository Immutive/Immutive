"""Regenerate the Japanese tables from measurements without consulting the working tree."""
import json
from pathlib import Path

root = Path(__file__).resolve().parent

def read(file):
    return json.loads((root / file).read_text(encoding="utf-8"))

trial = read("isolation.json")
repeat = read("reference.json")
candidate = read("edits.json")
assert trial["inputs"] == repeat["inputs"]
assert trial["inputs"]["beta6"] == candidate["inputs"]["beta6"]
assert trial["source"] == repeat["source"] == candidate["source"]
assert trial["projects"]["host"] == repeat["projects"]["host"]
for mode in ("single", "projects"):
    assert trial[mode]["host"] == candidate[mode]["host"]
    for group, expected in [(trial, 4), (candidate, 6), (repeat, 4)]:
        if mode not in group:
            continue
        assert len(group[mode]["groups"]) == expected
        assert all(len(sample[arm]["edits"]) == 6 for sample in group[mode]["groups"] for arm in sample["order"])

def comparison(data, mode, before, target, step, metric):
    item = data[mode][step]["effects"][target+"_over_"+before][metric]
    return f"{item['delta_pct']:+.1f}% ({item['lower']}/{item['n']})"

lines = ["# 128 か所から参照する計算を変えたときの診断", "",
         "初回は予熱前。編集では各プロセスの 6 回の中央値を使う。値はさらに全組の中央値。差は同一組の比の中央値で、括弧は値が小さくなった組数と有効な組数。CPU 時間の分母がゼロの組はその列から外す。割り当てはプロセス全体。", ""]
for data, mode, before, title in [
    (trial, "single", "beta5", "同一プロジェクトでの切り分け"),
    (trial, "projects", "beta5", "参照先変更の予備試験（他のビルドと重複し、採否に使用しない）"),
    (repeat, "projects", "beta5", "参照先変更の再測定"),
    (candidate, "single", "beta6", "同一プロジェクトでの製品比較"),
    (candidate, "projects", "beta6", "参照先変更での製品比較")]:
    lines += ["## " + title, "", "| 区間 | 版 | 要求 | 経過 ms | 基準比 | CPU ms | 基準比 | 割り当て B | 基準比 |",
              "| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |"]
    for step, word in [("initial", "初回"), ("edits", "編集")]:
        for key, label in [("document", "文書"), ("subsequent_build", "続く全体")]:
            for arm in data["inputs"]:
                values = data[mode][step]["medians"][arm]
                row = [word,arm,label]
                for metric, fmt in [("ms", ".2f"), ("cpu_ms", ".2f"), ("allocated_bytes", ",.0f")]:
                    name = key + "_" + metric
                    change = "基準" if arm == before else comparison(data, mode, before, arm, step, name)
                    row.extend([format(values[name],fmt),change])
                lines.append("| " + " | ".join(row) + " |")
    lines.append("")
(root / "tables.ja.md").write_text("\n".join(lines), encoding="utf-8")
