"""python3 -B view.py Results /path/to/recheck.html"""
import csv
from collections import Counter
from pathlib import Path
import sys

folder, output = map(Path, sys.argv[1:])
apps = {"factory": "工場", "configuration": "設定", "business": "受注"}
cases = dict(zip(("factory-price factory-break factory-pending factory-branch configuration-name "
                  "configuration-limit configuration-pending configuration-same-total configuration-history "
                  "business-customer business-repair business-sessions business-refresh business-pending-sku").split(),
                 "価格変更 休憩時間の変更 保留中に価格変更 取消後の分岐 名称変更 上限変更 保留中に最低数変更 同じ合計で行を交換 取消・再実行 顧客名の変更 数量訂正 2セッションの切替 在庫引当の更新 別商品の入力保留".split()))


def read(name):
    with (folder / name).open(encoding="utf-8-sig") as file:
        return list(csv.DictReader(file))


audit = read("audit.csv")
timings = read("apps.csv")
standalone = {row["operation"]: int(row["thread_only"]) for row in read("scope.csv")}
repeat = {(r["operation"],r["mode"],r["order"]):r for r in read("repeat.csv")}
times = {(r["operation"], r["mode"], r["order"]): r for r in timings}
if len(times) != len(timings) or len(times) != 84 or set(cases) != {r["case"] for r in audit if r["suite"] == "edits"}:
    raise ValueError("Expected 14 operations, three builds and both run orders")
lab = (Path(__file__).parent / "Lab/results.txt").read_text().splitlines()[-3:]


def counts(rows, mode):
    def pair(group):
        return sum(int(r[mode + "_skipped"]) for r in group), sum(int(r["requested"]) for r in group)
    skipped, total = pair(rows)
    rate = 100 * skipped / total
    split = [pair([r for r in rows if r["kind"] == k]) for k in ("custom", "range")]
    return (f'<td><b>{skipped:,} / {total:,}</b>　{rate:.1f}%'
            f'<div class="bar"><i style="width:{rate:.2f}%"></i></div></td>'
            + "".join(f"<td>{s:,} / {n:,}</td>" for s, n in split))


def overview(suite, mode):
    rows = [r for r in audit if r["suite"] == suite]
    total, skips, scope, blocked, failed = (sum(int(r[k]) for r in rows)
        for k in ("requested", mode + "_skipped", "scoped", "blocked", "failed"))
    cards = "".join(f"<div>{key}<b>{value:,}</b></div>" for key, value in (
        ("規則の判定要求", total), ("省略した評価", skips), ("実行した評価", total - skips), ("違反の判定", failed)))
    table = ""
    no_session = 0
    for app, title in apps.items():
        group = [r for r in rows if r["app"] == app]
        inside, stop = (sum(int(r[k]) for r in group) for k in ("scoped", "blocked"))
        no_session += (standalone[app + "-checks"] if suite == "checks" else
                       sum(standalone[case] for case in {r["case"] for r in group}))
        table += f"<tr><th>{title}</th>{counts(group, mode)}<td>{inside:,}（{stop:,}）</td></tr>"
    reference = (f"<p>同じ操作で StructuralView の連携を外し、スレッド内だけで照合すると {no_session:,} 回を省略。"
                 f"セッションを併用した場合の差は {skips-no_session:+,} 回です。</p>" if mode == "exact" else "")
    return f"""<section data-suite="{suite}"><noscript>{"既存の自動検査" if suite=="checks" else "追加の14操作"}</noscript><div class="cards" aria-live="polite">{cards}</div>
    <p>省略数 / 要求数を表示。違反の判定には前の判定を再利用した分も含みます。</p>
    <div class="scroll" tabindex="0"><table><thead><tr><th>アプリ</th><th>全規則</th><th>独自規則</th><th>範囲規則</th>
    <th>セッション内（うち停止）</th></tr></thead><tbody>{table}
    <tr class="all"><th>合計</th>{counts(rows, mode)}<td>{scope:,}（{blocked:,}）</td></tr></tbody></table></div>{reference}</section>"""


def operation(case, mode):
    group = [r for r in audit if r["case"] == case]
    data = [[times[case, m, order] for m in ("original", mode)] for order in ("original", "exact")]
    if len({(row["result"], row["n"]) for pair in data for row in pair}) != 1:
        raise ValueError(case)
    differences, cells = [], []
    for a, b in data:
        x, y = (float(r["median_us"]) for r in (a, b))
        differences.append(y - x)
        spread = " → ".join(f'{float(r["min_us"]):.3f}–{float(r["max_us"]):.3f}' for r in (a, b))
        followup = ""
        if mode == "exact":
            r0,r1=[repeat[case,m,a["order"]] for m in ("original","exact")]
            if any((r["result"],r["n"]) != (a["result"],a["n"]) for r in (r0,r1)):
                raise ValueError(case)
            differences.append(float(r1["median_us"]) - float(r0["median_us"]))
            followup=f'<small>追試　{r0["median_us"]} → {r1["median_us"]} µs</small>'
        cells.append(f'<td>{x:.3f} → {y:.3f}<small>{int(a["allocated_bytes"]):,} → {int(b["allocated_bytes"]):,} B</small>'
                     f'<details><summary>初回の幅と詳細</summary>{spread} µs{followup}</details></td>')
    tag = "down" if max(differences) < 0 else "up" if min(differences) > 0 else "mixed"
    app = apps[case.split("-")[0]]
    result = {"down": "短縮", "up": "延長", "mixed": "不一致・同値"}[tag]
    return tag, (f'<tr data-tag="{tag}"><th>{app} · {cases[case]}<small class="{tag}">{result}</small></th>'
                 f'{counts(group, mode)}{"".join(cells)}</tr>')


def panel(mode):
    notes = {"session": "StructuralView が同期的に検証する間だけ、同じ編集セッションの直前の入力と照合します。",
             "exact": "セッション内と同じ処理に加え、外側でも型別・スレッド別の直前の入力と照合します。"}
    rows = [operation(k, mode) for k in cases]
    totals = Counter(k for k, row in rows)
    return f"""<article data-mode="{mode}"><p>{notes[mode]} 対象は値の変化を正確に判定できる整数3項目のモデルです。
    入力を照合し、変わった項目を読まない規則の結果を再利用します。変換失敗があるセッションなどでは再利用を停止します。</p>
    {overview("checks", mode)}{overview("edits", mode)}
    <h2>追加の14操作で、時間も短くなったか</h2>
    <p class="score">全試行で短縮 <b>{totals['down']}</b>　全試行で延長 <b>{totals['up']}</b>　不一致・同値 <b>{totals['mixed']}</b></p>
    <p>各セルは通常版 → 試作の順。時間は1操作あたりの中央値（µs）、下段は割り当て量です。省略数は別に各操作を2回行って数えました。</p>
    <p class="none" hidden>この条件に該当する操作はありません。</p>
    <div class="scroll" tabindex="0"><table><thead><tr><th>操作</th><th>全規則</th><th>独自規則</th><th>範囲規則</th>
    <th>通常版を先に実行</th><th>通常版を最後に実行</th></tr></thead><tbody>{''.join(r for _, r in rows)}</tbody></table></div></article>"""


def other():
    rows = ""
    for name, line in zip(("装置制御", "データ処理", "レポート"), lab):
        _, _, n, _, _, adjacent, seen, skipped = line.split()
        rows += f"<tr><th>{name}</th><td>対象なし</td><td>{int(n)}</td><td>{int(adjacent)}</td><td>{int(seen)}</td><td>{int(skipped)}</td></tr>"
    return rows


page = """<!doctype html>
<html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>規則の再検証を省けるか · Immutive</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#edf2f5;color:#172e41;font:15px/1.6 system-ui,sans-serif;font-variant-numeric:tabular-nums}
main{max-width:1130px;margin:auto;padding:24px}header{background:#12374a;color:white;padding:24px;border-radius:15px}
header b{color:#a4ece0;letter-spacing:.05em}h1{font-size:clamp(22px,3.8vw,34px);margin:.35em 0}h2{font-size:21px;margin:28px 0 6px}p{margin:8px 0 14px}
nav,.cards{display:grid;gap:10px;grid-template-columns:repeat(3,1fr);margin:16px 0}
label{font-weight:600;font-size:14px}select{display:block;background:white;border:1px solid #91a6b4;padding:10px;border-radius:8px;width:100%;font:inherit;color:inherit;margin-top:5px}
.cards{grid-template-columns:repeat(4,1fr)}.cards div,.scroll{background:white;border-radius:12px}
.cards div{padding:13px 18px;font-size:14px}.cards b{display:block;font-size:25px}.cards div:nth-child(2){background:#086554;color:white}
.scroll{overflow:auto;border:1px solid #d3dfe6}table{border-collapse:collapse;width:100%;white-space:nowrap;text-align:right}
th,td{padding:11px 14px;border-bottom:1px solid #e1e8ed}th:first-child{text-align:left;position:sticky;left:0;background:white;white-space:normal;min-width:132px}
thead th,.all,thead th:first-child,.all th:first-child{background:#dfeaf0;font-weight:650}thead{font-size:14px}
.bar{height:5px;border-radius:6px;background:#e2ecea;margin-top:5px}.bar i{display:block;background:#087566;height:100%;border-radius:6px}
small,details,footer{display:block;font-size:13px;color:#536576}summary{cursor:pointer;text-decoration:underline}
.up{color:#a12c19}.down{color:#076252}.mixed{color:#84520c}.score b{font-size:22px}footer{padding:18px 0}
@media(max-width:720px){main{padding:12px}nav{grid-template-columns:1fr}.cards{grid-template-columns:1fr 1fr}header{padding:16px}td,th{padding:9px;font-size:14px}}
</style><main>
<header><b>Immutive.Invariants　／　研究試作 #536</b><h1>変更の影響を受けない規則を省けるか</h1>
業務規則を変更せず、6アプリで調査。公開製品にこの最適化は含まれていません。
<p>セッションの外も照合したとき、既存検査の省略は14,070 / 19,460回。編集14操作を4回ずつ比べると、一貫して短縮したのは2操作、延長も2操作、残り10操作は結果が揺れました。</p></header>
<nav aria-label="表示条件">
<label>再利用の範囲<select id="mode"><option value="exact">セッションの外も照合</option><option value="session">編集セッション内のみ</option></select></label>
<label>上段の集計対象<select id="suite"><option value="checks">既存の自動検査</option><option value="edits">追加の14操作を各2回</option></select></label>
<label>下段の操作を絞り込み<select id="tag"><option value="all">すべて</option><option value="up">全試行で延長</option><option value="mixed">不一致・同値</option><option value="down">全試行で短縮</option></select></label></nav>
<noscript>切り替えには JavaScript が必要です。</noscript>
<h2>Invariants を使う3アプリ</h2>
""" + panel("session") + panel("exact") + """
<footer>各操作をウォームアップ後、7区間で計測。時間の幅は区間平均の最小～最大です。判定と絞り込みは、セッション内のみの場合は実行順を入れ替えた2試行、セッション外も照合する場合は詳細欄の追試を含む4試行が対象です。小さな時間差は測定の揺れを含みます。省略率から実運用の速度は推定できません。</footer>
<h2>Invariants の対象規則がない3アプリ</h2>
<p>StateMachines の状態検査を別に観測しました。同じ機械で、状態の全整数が直前または過去と一致した回数です。全件を実行しており、上の集計に含めていません。</p>
<div class="scroll" tabindex="0"><table><thead><tr><th>アプリ</th><th>Invariants</th><th>状態検査</th><th>直前と一致</th><th>過去と一致</th><th>実際の省略</th></tr></thead>
<tbody>""" + other() + """</tbody></table></div>
<footer>出典　#536 · audit.csv ／ apps.csv ／ repeat.csv ／ scope.csv ／ Lab/results.txt　　過去との一致は直前との一致も含み、全履歴を保持した場合の上限です。</footer>
</main><script>
function update(){
 const val=id=>document.getElementById(id).value;
 for(const attr of ['mode','suite','tag']){
  const selected=val(attr);
  for(const el of document.querySelectorAll('[data-'+attr+']'))
   el.hidden=selected!=='all' && el.dataset[attr]!==selected;
 }
 for(const box of document.querySelectorAll('article'))
  box.querySelector('.none').hidden=!!box.querySelector('tr[data-tag]:not([hidden])');
}
for(const el of document.querySelectorAll('select'))el.addEventListener('change',update);
update();
</script></html>"""
output.write_text(page, encoding="utf-8")
