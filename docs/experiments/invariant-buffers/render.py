"""Render the #529 operation comparison as a standalone, offline HTML file."""
from collections import Counter
from html import escape
from pathlib import Path
import csv
import sys
from math import isfinite

APPS = {
    "factory": ("FactorySimulator", "勤務と休憩", [
        "勤務時間内に収まる休憩を検証", "勤務の開始時刻が範囲外", "休憩の合計が1,441分。アプリは重なりなど4か所を案内",
        "不正な休憩を検証し、1行を直して再検証"]),
    "configuration": ("ConfigurationEditor", "設定容量", [
        "上限と割当数はともに64", "上限63に対して64を割当", "上限と割当数がともに65。違反は2件、訂正先は3か所",
        "上限と枠数を編集し、3か所の案内を確認して訂正"]),
    "business": ("BusinessDataManagement", "在庫引当", [
        "同一商品の2行を合算して40個を引当可能", "合計41個で在庫数40を超過", "合計101個で数量範囲と在庫の両方に違反",
        "注文を拒否して元の台帳を保ち、訂正後に40個を引当"]),
}
ORDERS = {
    "valid": ("受理", "39個で全条件を満たす"),
    "one": ("違反1件", "5個で荷姿の条件に違反"),
    "two": ("違反2件", "42個で在庫と予算を超過"),
    "three": ("違反3件", "41個で在庫、予算、荷姿に違反"),
    "four": ("違反4件", "101個で数量の範囲にも違反"),
    "no-accepted": ("3回で中断", "41、40、42を検査。採用は0件で、実現可否は未確定"),
    "first": ("1件を提案", "希望の41個に近い順に調べ、4回目に39個を採用"),
    "all": ("全件を提示", "1～100個を全て調べ、3～39個の3の倍数を13件採用"),
    "empty": ("採用なし", "4入力の全てを拒否。モデル生成なし"),
    "single": ("採用上限1件", "4入力の先頭で既存モデルを返し、末尾かどうかを確認"),
    "multiple": ("4件とも採用", "4入力に対して同じ既存モデルを返す"),
}
MODES = ("baseline", "candidate")
LABELS = {"down": "両順で短縮", "up": "両順で延長", "mixed": "方向が不一致", "same": "両順で同値"}
MEM = {"down": "削減", "up": "増加", "mixed": "方向が不一致", "same": "同量"}


def read(path, unit, cases):
    data = {case: {} for case in cases}
    with Path(path).open(encoding="utf-8-sig") as f:
        for row in csv.DictReader(f):
            key = (row["order"], row["mode"])
            group = data[row["case"]]
            low, mid, high = [float(row[k + "_" + unit]) for k in ("low", "median", "high")]
            size = int(row["allocated_bytes"])
            if key in group or size < 0 or not (0 < low <= mid <= high and isfinite(high)):
                raise ValueError(row)
            group[key] = (mid, size, low, high, row["checksum"], row.get("iterations"))
    for case, rows in data.items():
        if set(rows) != {(a, b) for a in MODES for b in MODES} or len({r[4:] for r in rows.values()}) != 1:
            raise ValueError(f"Missing or inconsistent data for {case}")
    return data


def direction(values):
    signs = {(b > a) - (b < a) for a, b in values}
    return "down" if signs == {-1} else "up" if signs == {1} else "same" if signs == {0} else "mixed"


def row(group, case, title, detail, records):
    unit, precision = ("ns", 2) if group == "orders" else ("µs", 3)
    a, b = [[records[o, mode] for mode in MODES] for o in MODES]
    times = [(x[0], y[0]) for x, y in (a, b)]
    allocations = [(x[1], y[1]) for x, y in (a, b)]
    t, m = direction(times), direction(allocations)
    def fmt(x):
        return f"{x:,.{precision}f}"
    def clock(i):
        x, y = times[i]
        d = (y / x - 1) * 100
        pct = f"{d:+.1f}%" if abs(d) >= .05 else ("±0%" if x == y else ("+&lt;0.1%" if d > 0 else "−&lt;0.1%"))
        return f'<div class="cell"><small>{["変更前から","変更後から"][i]}測定 · {unit}</small>{fmt(x)} → <strong>{fmt(y)}</strong> <span class="{direction([(x,y)])}">{pct}</span></div>'
    bytes_text = "<br>".join(f"{x:,} → <strong>{y:,}</strong>" for x,y in (allocations[:1] if allocations[0] == allocations[1] else allocations))
    def extent(pair):
        return " → ".join(f"{fmt(v[2])}～{fmt(v[3])}" for v in pair)
    return f"""<details data-time="{t}" data-memory="{m}">
<summary><div class="name"><b>{title}</b><span class="{t}">{LABELS[t]}</span></div>
<div class="cell mem"><small>割り当て · B</small>{bytes_text} <span class="{m}">{MEM[m]}</span></div>{clock(0)}{clock(1)}</summary>
<div class="info"><strong>{detail}。</strong> <code>{escape(case)}</code>
<div>各区間の平均時間の最小～最大（{unit}）を変更前 → 変更後で表示</div>
<div>変更前から測定　{extent(a)}</div><div>変更後から測定　{extent(b)}</div></div></details>"""


def render(orders, apps, out):
    names = ["valid", "single", "multiple", "repair"]
    labels = ["受理", "違反1件", "複数違反", "訂正まで"]
    app_data = read(apps, "us", [key + "-" + suffix for key in APPS for suffix in names])
    order_data = read(orders, "ns", ORDERS)
    groups = []
    options = []
    def section(key, heading, subtitle, entries):
        options.append(f'<option value="{key}">{heading}</option>')
        groups.append(f'<section data-key="{key}"><h2>{heading} <small>{subtitle}</small></h2>' + "".join(entries) + "</section>")
    for key, (name, topic, descriptions) in APPS.items():
        cases = [key + "-" + s for s in names]
        section(key, name, topic, [row(key, c, label, desc, app_data[c]) for c, label, desc in zip(cases, labels, descriptions)])
    for key, head, sub, keys in [
            ("try", "受注例 · TryCreate", "注文を1件検証", list(ORDERS)[:5]),
            ("scan", "受注例 · Scan", "候補探索と注文の検証", list(ORDERS)[5:8]),
            ("fixed", "探索単体 · Scan", "注文の検証を含まない比較用の入力", list(ORDERS)[8:])]:
        section(key, head, sub, [row("orders", c, *ORDERS[c], order_data[c]) for c in keys])
    metrics = Counter(direction([[rows[o, n][1] for n in MODES] for o in MODES]) for rows in app_data.values())
    heads = {"down":"減少","up":"増加","same":"同量","mixed":"不一致"}
    summary = "　".join(f"{heads[k]} {metrics[k]}件" for k in heads if metrics[k])
    Path(out).write_text(PAGE.replace("@SUMMARY@", summary).replace("@FILTERS@", "".join(options))
                         .replace("@ROWS@", "".join(groups)), encoding="utf-8")


PAGE = """<!doctype html>
<html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Immutive.Invariants ／ 変更前後の比較 #529</title>
<style>
:root{--ink:#162e42;--line:#d8e0e6;--dust:#4b6271;--deep:#10374a;--accent:#086861}
*{box-sizing:border-box}body{margin:0;background:#f2f5f6;color:var(--ink);font:15px/1.65 system-ui,"Yu Gothic",sans-serif;font-variant-numeric:tabular-nums}
main{max-width:1200px;padding:24px;margin:auto}header{background:var(--deep);color:white;border-radius:16px;padding:24px 30px}
h1,h2,p{margin:0}h1{font-size:clamp(22px,4vw,32px);letter-spacing:.02em}header p{color:#d5e8ec}header b{color:#98eee1;letter-spacing:.04em;font-size:13px}
header div{border-top:1px solid #ffffff45;margin-top:16px;padding-top:13px;display:flex;flex-wrap:wrap;gap:4px 20px}
aside{padding:14px 2px;font-size:14px;color:var(--dust)}nav{display:flex;align-items:center;gap:10px 22px;flex-wrap:wrap;background:white;border-radius:12px;border:1px solid var(--line);padding:13px}
label{font-size:13px;color:var(--dust);display:grid;gap:3px}select,button{color:var(--ink);font:inherit;font-weight:600;border:1px solid #bacad3;background:#fff;border-radius:7px;padding:7px;cursor:pointer}
button{font-size:13px;align-self:flex-end}output{margin-left:auto;font-size:13px;color:var(--accent)}[hidden]{display:none!important}
h2{font-size:18px;margin:23px 0 7px;overflow-wrap:anywhere}small{font-size:13px;color:var(--dust);font-weight:400}h2 small{margin-left:10px}
details{background:white;border-bottom:1px solid var(--line)}details:first-of-type{border-radius:10px 10px 0 0}details:last-child{border-radius:0 0 10px 10px}
summary{list-style:none;cursor:pointer;display:grid;grid-template-columns:1.04fr 1.04fr 1.46fr 1.46fr;gap:8px;padding:13px 16px;align-items:center}
summary::-webkit-details-marker{display:none}summary:hover,summary:focus-visible,details[open] summary{background:#e5f1f2}
.cell{font-size:14px}.cell small{display:block}.name{padding-left:20px;position:relative}.name:before{content:"＋";position:absolute;left:-2px;top:0;color:var(--accent)}
details[open] .name:before{content:"−"}.name b{display:block}.name span{font-size:12px;font-weight:600}.cell span{display:inline-block;font-size:12px;margin-left:5px}
.down{color:#006855}.up{color:#b23225}.mixed{color:#8b5108}.same{color:var(--dust)}
.info,footer{font-size:13px;color:var(--dust);padding:14px 18px;overflow-wrap:anywhere}.info strong{font-size:14px;color:var(--ink)}.info div:first-of-type{margin-top:6px}
footer{padding-left:0}code{font-size:12px}#none{margin-top:18px}
@media(max-width:1010px){summary{grid-template-columns:1fr 1fr;gap:10px}.cell{white-space:normal}.cell span{display:inline-block}.name,.cell{min-width:0}.cell strong{white-space:nowrap}}
@media(max-width:680px){main{padding:12px}header{padding:20px}nav{display:grid;grid-template-columns:1fr 1fr;gap:8px}label:first-child{grid-column:1/-1}label,select{min-width:0}output{margin:0;grid-column:1/-1;grid-row:4}h2 small{display:block;margin:0}summary{padding:12px;gap:8px}.cell{font-size:13px}.cell:not(.mem) span{display:block;margin:0}.cell small{font-size:11px}header div{font-size:14px}}
@media(max-width:370px){summary,nav{grid-template-columns:1fr}}
</style>
<main>
<header><b>Immutive.Invariants　／　検証 #529</b>
<h1>違反の通知と入力候補の探索</h1>
<p>同じ業務コードを 1.1.0 開発版の変更前と PR #531 適用後で比較。公開済み 1.0.0 と Optimize 単独の効果は比較対象外です。</p>
<div><strong>既存3アプリ全12操作の割り当て</strong><span>@SUMMARY@</span></div></header>
<aside>数値は常に <b>変更前 → 変更後</b> の順です。実行順を入れ替えた2回の計測を併記します。時間の増減は各中央値の差で、統計的な有意差は判定していません。行を開くと条件とばらつきを確認できます。<br>
既存3アプリはすべて TryCreate を使用。Scan の利用は0件です。描画と永続化を含まず、規則の再検証は省いていません。</aside>
<nav hidden id="filters">
<label>対象<select id="category"><option value="all">すべて</option><option value="apps">既存3アプリ</option>@FILTERS@</select></label>
<label>所要時間<select id="time"><option value="all">すべて</option><option value="up">両順で延長</option><option value="mixed">方向が不一致</option><option value="same">両順で同値</option><option value="down">両順で短縮</option></select></label>
<label>割り当て<select id="memory"><option value="all">すべて</option><option value="down">削減</option><option value="same">同量</option><option value="up">増加</option><option value="mixed">方向が不一致</option></select></label>
<button type="button" id="reset">解除</button><output id="counts" aria-live="polite"></output>
</nav><p id="none" hidden>該当する操作はありません。絞り込みを解除してみてください。</p>
@ROWS@
<footer>各操作のウォームアップ後、3アプリは7区間、受注例と探索単体は9区間で測定。時間は1操作当たりの区間平均の中央値、割り当ては実行スレッドの1操作当たりのバイト数の中央値です。保持メモリや初回起動費用は含みません。割り当てが両順で異なる場合は、変更前から測定した結果を上段に表示します。方向が不一致には片方だけ同値の場合も含みます。</footer>
</main>
<script>
const get=id=>document.getElementById(id), controls=[...document.querySelectorAll('select')];
function filter(){
 const [scope,time,memory]=controls.map(x=>x.value);
 const counts={up:0,down:0,same:0,mixed:0};
 let total=0;
 for(const s of document.querySelectorAll('section')){
  const key=s.dataset.key, match=scope==='all'||scope===key||(scope==='apps'&&['factory','configuration','business'].includes(key));
  let count=0;
  for(const d of s.querySelectorAll('details')){
   const v=d.dataset;
   d.hidden=!match||(time!=='all'&&v.time!==time)||(memory!=='all'&&v.memory!==memory);
   if(!d.hidden){count++;total++;counts[v.time]++;}
  }
  s.hidden=!count;
 }
 get('none').hidden=total!==0;
 get('counts').textContent='表示 '+total+'件　短縮 '+counts.down+' ／ 延長 '+counts.up+' ／ 不一致 '+counts.mixed+' ／ 同値 '+counts.same;
}
for(const s of controls)s.addEventListener('change',filter);
get('reset').onclick=()=>{for(const s of controls)s.value='all';filter()};
get('filters').hidden=false;filter();
</script></html>"""

if __name__ == "__main__":
    render(*sys.argv[1:])
