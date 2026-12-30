"""Keep warm-ups and all pairs. Summaries exclude turn zero in each project."""
from collections import defaultdict
from pathlib import Path
from statistics import median
import sys

root = Path(__file__).resolve().parent
points = [line[5:] for line in Path(sys.argv[1]).read_text().splitlines() if line.startswith("TIME,")]
columns = ["project", "turn", "version", "elapsed_ms", "cpu_ms", "allocated_bytes", "diagnostics"]
records = defaultdict(dict)
for row in points:
    name, turn, version, *values = row.split(",")
    key = (int(turn),version)
    assert key not in records[name]
    records[name][key] = tuple(map(float,values))
assert len(records)==4 and len(points)==40 and all(len(r)==10 for r in records.values())
(root/"data.csv").write_text(",".join(columns)+"\n"+"\n".join(points)+"\n")
out = ["# 実際のソース全体で繰り返したときの負荷", "",
       "固定した4製品のソースを使い、全体に PureByDefault を指定した。生成済みの同じ Compilation を使い、各回で新しく解析を依頼した。表は Roslyn の WithAnalyzers から GetAnalyzerDiagnosticsAsync が戻るまでの時間、プロセス全体の CPU と .NET の割り当て量。測定範囲は対象製品の診断全体で、通常メソッド以外も含む。DLL 読み込み、生成、コンパイラのエラー確認と結果の文字列比較は除外した。ビルド所要時間や IDE の応答時間は別の指標。", "",
       "製品ごとに両版を一度ずつ実行後、先頭の版を rc.3、rc.2、rc.2、rc.3 にした4組を測定した。各組で同じ版の診断、位置、件数が初回と一致することを確認した。中央値と各組の比の中央値は別計算。プロセス内の並行処理、JIT や GC の影響を含む。個別値は [data.csv](data.csv)。", "",
       "| 製品 | 指標 | rc.2 | rc.3 | 変化 |", "|---|---|---:|---:|---:|"]
def table(name, source):
    for k, label in enumerate(["経過 ms","CPU ms","割り当て MiB"]):
        def sample(arm):
            return [sum(r[turn,arm][k] for r in source) / (1048576 if k == 2 else 1) for turn in range(1,5)]
        a,b = [sample(arm) for arm in ("rc.2","rc.3")]
        change = median(x/y for x,y in zip(b,a)) - 1 if min(a)>0 else None
        change = "—" if change is None else f"{change:+.1%}"
        out.append(f"| {name} | {label} | {median(a):.2f} | {median(b):.2f} | {change} |")
for name, arm in records.items():
    table(name,[arm])
table("4製品の同じ回の合計", list(records.values()))
(root/"README.ja.md").write_text("\n".join(out)+"\n")
print("\n".join(out[-3:]))
