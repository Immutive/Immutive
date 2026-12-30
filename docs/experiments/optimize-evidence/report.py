"""Build one offline interactive report. Consumes only recorded runs."""
from pathlib import Path
from statistics import median
import json
import sys

steps, scopes, plans, raw, work, storage = [], {}, {}, {}, {}, {}
for line in Path(sys.argv[1]).read_text(encoding="utf8").splitlines():
    kind, *xs = line.split(",")
    if kind == "STORAGE":
        storage[xs[0]] = list(map(int, xs[1:]))
    if kind == "PLAN" and xs[-1] != "-":
        plans[int(xs[-1])] = [xs[2], *map(int, xs[4:7])]
    if kind == "SCOPE":
        scopes[int(xs[0])] = list(map(int, xs[1:]))
    if kind == "STEP":
        steps.append(xs)
    if kind == "WORK":
        work.setdefault(xs[0], {})[xs[1]] = list(map(int, xs[2:]))
    if kind == "RUN":
        test, mode, n, ns, size, hits, pairs, shares, digest, series = xs
        times = list(map(float, series.split()))
        assert len(times) == 7 and median(times) == float(ns)
        raw.setdefault(test, {}).setdefault(mode, []).append(
            [int(n), float(size), int(hits), int(pairs), int(shares), digest, times])
assert len(steps) == 10 and len(raw) == 8 and set(scopes) == set(plans) == set(range(32))
assert work["mixed"]["Exact"][:2] == [24, 32] and work["mixed"]["Auto"][:2] == [24, 0]
rows = {}
for test, modes in raw.items():
    assert len(modes) == 10 and len({r[5] for runs in modes.values() for r in runs}) == 1
    rows[test] = {}
    for mode, runs in modes.items():
        n, _, hits, pairs, shares, *_ = runs[0]
        assert all([r[0], *r[2:5]] == [n, hits, pairs, shares] for r in runs)
        times = [t for r in runs for t in r[-1]]
        rows[test][mode] = [median(times), median(r[1] for r in runs), n, hits, pairs, shares,
                            min(times), max(times), len(times)]
html = r"""<!doctype html><html lang="ja"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>どの計算を省ける？ ｜ Immutive #444</title>
<style>
*{box-sizing:border-box}body{background:#f1f4f8;color:#17334d;margin:0;font:15px/1.65 system-ui,sans-serif;font-variant-numeric:tabular-nums}
main{width:min(100%,970px);margin:auto;padding:25px}
header,.row,nav{display:flex;gap:8px;flex-wrap:wrap;align-items:center;justify-content:space-between}
header{font-weight:660;color:#476179;font-size:14px}
h1{font-size:clamp(24px,4vw,40px);letter-spacing:-.04em;line-height:1.25;margin:15px 0}
h2{font-size:20px;margin:0}h3{font-size:16px;margin:0 0 6px}
section{background:white;border-radius:18px;border:1px solid #d6dfe9;margin:18px 0;padding:22px 26px}
p{margin:8px 0}small,footer,summary,.sub{font-size:13px;color:#4c647c}
button,select{max-width:100%;color:inherit;border:1px solid #c2ced9;border-radius:9px;background:white;padding:7px 13px;font:inherit;cursor:pointer}
select{width:100%;margin:12px 0 4px;font-weight:650}
button[aria-pressed=true],#next{color:white;background:#18576c;border-color:#18576c}
button:hover,select:hover{border-color:#005948}button:disabled{opacity:.45}
button:focus-visible,select:focus-visible,summary:focus-visible{outline:3px solid #e58232;outline-offset:2px}
#flags{display:grid;grid-template-columns:repeat(5,1fr);gap:6px;margin:14px 0}
#flags button{padding:10px 0;font-size:14px;font-weight:650}#flags span{display:block;font-size:12px;font-weight:400}
#flags button[aria-pressed=true]{background:#00685a;border-color:#00685a}
#preset button{font-size:13px}#preset{justify-content:flex-start}
.two{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:10px;margin:16px 0 8px}
article,.stat{background:#f3f7fa;border-radius:12px;padding:14px}
strong{font-size:25px;line-height:1.4;color:#005e4e}
meter{display:block;width:100%;height:16px;margin:8px 0;accent-color:#00685a}
.note{background:#e6f4ee;color:#005948;border-radius:10px;padding:12px 15px;margin:12px 0}
.warn{background:#fff0dc;color:#883c00}
#steps{display:grid;grid-template-columns:repeat(10,1fr);gap:5px;margin:14px 0}
#steps button{padding:4px 0}
#values{display:grid;grid-template-columns:repeat(4,1fr);gap:8px}
.stat strong,.stat small{display:block}
table{border-collapse:collapse;width:100%;font-size:14px;margin:8px 0 4px}
td,th{padding:8px 6px;text-align:right;border-bottom:1px solid #e1e9ef}
td:first-child,th:first-child{text-align:left}
td:nth-child(2){width:24%}i{display:block;height:9px;min-width:1px;background:#9bafc2;border-radius:3px}
.auto{color:#006254;font-weight:700;background:#f1faf6}.auto i{background:#008372}.hand i{background:#7753a0}
summary{font-weight:650;cursor:pointer}details{margin-top:14px}
@media(max-width:780px){#flags{grid-template-columns:repeat(3,1fr)}td:nth-child(2),th:nth-child(2){display:none}td,th{padding:7px 3px;font-size:13px}}
@media(max-width:610px){main{padding:14px 9px}section{padding:15px 12px}#flags{grid-template-columns:repeat(2,1fr)}#flags button{font-size:13px;padding:6px 0}#flags button:last-child{grid-column:span 2}
.two{grid-template-columns:1fr}#values{grid-template-columns:repeat(2,minmax(0,1fr))}.stat{padding:8px 10px}strong{font-size:21px}h2{font-size:17px}
td,th{font-size:11px;padding:7px 2px}table{table-layout:fixed}td:first-child,th:first-child{width:32%}td:last-child,th:last-child{width:19%}
td{overflow-wrap:anywhere}nav button,select{font-size:14px}#steps{gap:3px}#steps button{font-size:13px}}
</style>
<main>
<header><span>Immutive　/　Optimize</span><span>研究 #444　·　.NET 10</span></header>
<h1>何が分かれば、計算を省ける？</h1>
<p>5製品から得た情報を選ぶと、C# で検証した32通りの結果に切り替わります。</p>
<section>
<div class="row"><h2>01　最適化の根拠を選ぶ</h2><span id="count" class="sub"></span></div>
<div id="flags"></div>
<nav id="preset"><button data-m="0">すべて外す</button><button data-m="15">編集情報を外す</button><button data-m="31">すべて使う</button></nav>
<div class="two" aria-live="polite">
<article><h3>工場エディター　｜　32操作</h3><strong id="reuse"></strong><meter id="meter" min="0" max="32"></meter><p id="detail"></p>
<small>単価、未使用の製品の速度、シフト終了、使用中の製品の速度を各8回変更。生成器の取得した根拠を実行時に絞りました。</small></article>
<article><h3>生産明細の合計　｜　32操作</h3><strong id="save"></strong><p id="decision"></p>
<small>数量を8回、設備番号を24回変更。数量の二乗の合計を求める補助実験です。実際に型や属性を変え、32種類のソースをコンパイルしました。</small></article>
</div>
<div id="tip" class="note"></div>
<small>この切り替えが反映されるのは上の2例です。下の操作と時間は、5つの根拠を使える状態での独立した実験です。</small>
</section>
<section>
<div class="row"><h2>02　工場での操作をたどる</h2><nav><button id="prev">← 前</button><button id="next">次の操作 →</button></nav></div>
<div id="steps" aria-label="操作記録"></div>
<h3 id="action"></h3><div id="values"></div><div id="why" class="note" aria-live="polite"></div>
<small>実際の編集記録を再生します。製品Aを生産中です。休憩は開始720分、終了780分。入力エラーの間は最後に有効だった計算結果を表示します。</small>
</section>
<section>
<h2>03　手書き版と比べる</h2>
<select id="case" aria-label="計測条件"></select>
<p class="sub" id="reason"></p><div class="note" id="summary"></div>
<table><thead><tr><th>実装</th><th></th><th>時間 / 回</th><th>割当 B</th><th>比較行</th></tr></thead><tbody id="rows"></tbody></table>
<small>比較行は速度表の新旧で突き合わせた行数を1操作当たりに換算しています。既存の検証や配列作成で触れた行、ID検索は含みません。</small>
<div id="storage" class="note" hidden></div>
<details><summary>実装の違いと測定範囲</summary>
<p>自動は、構造の定義と実際の書き込みを結び付けます。「ID取得」は毎回 StructuralView の項目IDを読み取ります。「複製」は単価と速度1行だけを編集中に、配列と変更行の新規作成を維持します。「共有」は参照の違いを観測しない場合に限る実験です。手書き版は各条件に専用の判断を実装しています。</p>
<p>Linux x64、.NET 10 Release、1つの仮想CPUに固定。Editor.Set から履歴、検証、プレビューまでを含みます。初回構築・Web描画を除外。棒は最長時間に対する割合です。小差の順位は安定しません。</p>
<div id="spread" class="sub"></div></details></section>
<footer>この画面は実行記録の閲覧用です。計算式とアプリの版を限定しています。ソース一式の --edit で、工場に自分の数値を入力して試せます。</footer>
</main>
<script>
const [steps,scope,plans,runs,storage]=__DATA__;
const $=id=>document.getElementById(id), fmt=(v,d=2)=>Number(v).toLocaleString("ja-JP",{maximumFractionDigits:d});
const labels=[["Immutability","行の不変性",1],["ValueCollections","更新元・索引",4],["Purity","式の純粋性",16],["Invariants","値の範囲・規則",8],["StructuralView","編集した項目",2]];
let mask=31;
function select(m){
 mask=m;
 let code=0, n=0;
 [...$("flags").children].forEach((b,i)=>{let on=!!(m&(1<<i));b.setAttribute("aria-pressed",on);if(on){n++;code|=labels[i][2]}});
 $("count").textContent=n+" / 5 を使用";
 let [hits,,checks,reslices]=scope[code], [route,scans,patches,reuses]=plans[m];
 $("meter").value=hits;
 $("reuse").textContent=hits+" 回 再利用";
 $("detail").textContent="全計算 "+(32-hits)+" 回。"+(hits?"単価8回"+(hits>=16?"、未使用の速度8回":"")+(reslices?"、シフト8回で生産能力を再利用。":"で再利用。"):"");
 $("save").textContent=scans?"全件集計 32 回":"差分 "+patches+" 回・省略 "+reuses+" 回";
 $("decision").textContent=route==="full"?"この試作の差分化に必要な3つの根拠がそろいません。":route==="checked"?"数量の上限が不明。オーバーフローを検査しながら差分更新します。":"数量の上限から合計の安全性を確認でき、差分加算のオーバーフロー検査も省けます。";
 $("tip").textContent=!(m&16)?"StructuralViewの情報がない場合、この方式では編集された項目が分かりません。前回の比較方式は下の表で確認できます。":!(m&1)?"以前の行が後から変わる可能性を排除できないため、再利用を見送ります。":!(m&2)?"今回の工場では単価変更を扱えます。どの製品の速度を参照したかを調べる索引は使えません。":!(m&4)||!(m&8)?"シフトの検査式と制約の根拠を両方確認できるまで、シフト変更は全計算に戻します。":"生産能力は24回再利用できました。シフト変更時は稼働時間を使って日産量と電力量を更新し、使用中の速度変更8回は全計算します。";
}
labels.forEach(([name,desc],i)=>{let b=document.createElement("button");b.innerHTML=name+"<span>"+desc+"</span>";b.onclick=()=>select(mask^(1<<i));$("flags").append(b)});
[...$("preset").children].forEach(b=>b.onclick=()=>select(+b.dataset.m));select(31);
const actions=["製品Aの速度を120に","単価を40円に","未使用の製品Bの速度を85に","シフト終了を1,080分に","単価に bad と入力","単価エラーのままAの速度を100に","単価を45円に訂正","単価を50円に","シフト開始を740分に","シフト開始を480分に訂正"];
const reasons=["充填速度が包装速度の110を超えました。日産量を求め直します。","直前の有効な状態から変えたのは単価だけ。速度表が別配列になっても中身は比較しません。","使用中の製品に対応する速度のIDを索引から調べます。Bの速度は今の生産量に影響しません。","稼働時間が60分増えました。生産能力を使い回して日産量と電力量を更新します。","単価を数値にできません。有効な設定で計算し直し、プレビューを維持します。","入力欄は100でも有効な設定は120のまま。ここで速度の変更を忘れると次の結果が誤ります。","最後の操作だけ見ると単価変更ですが、保留中の速度も一緒に反映されます。全計算して59,400本から54,000本に変わります。","直前に保留がないので、今度は単価だけ反映できます。","休憩合計の制約は通りますが、720分からの休憩をシフト内に収められません。元の検証でエラーにします。","保留を解除し再計算します。"];
let pos=0;
function show(i){
 pos=i;
 let [,id,text,held,price,speed,minutes,out,cost,plan]=steps[i];
 $("prev").disabled=!i;$("next").textContent=i===9?"先頭へ":"次の操作 →";
 [...$("steps").children].forEach((b,k)=>b.setAttribute("aria-pressed",i===k));
 $("action").textContent=(i+1)+" / 10　"+actions[i];
 $("values").replaceChildren();
 for(const [label,value] of [["有効な速度 A",speed],["稼働時間（分）",fmt(minutes)],["日産量（本）",fmt(out)],["電力費（円/本）",fmt(cost,6)]]){
 let e=document.createElement("div");e.className="stat";
 e.innerHTML="<small>"+label+"</small><strong>"+value+"</strong>";$("values").append(e);
 }
 $("why").className=held==="True"?"note warn":"note";
 $("why").innerHTML="<b>"+(held==="True"?"入力エラーで保留":({Full:"全計算",Price:"単価の式だけ更新",Unused:"生産量を再利用",Shift:"時間に関係する計算だけ更新"})[plan])+"</b><br>"+reasons[i];
}
actions.forEach((a,i)=>{let b=document.createElement("button");b.textContent=i+1;b.title=a;b.onclick=()=>show(i);$("steps").append(b)});
$("next").onclick=()=>show((pos+1)%10);$("prev").onclick=()=>show(Math.max(0,pos-1));show(0);
const choices={
 "dirty-4096":["4,096行 ｜ 速度を編集した後の単価変更","32台 × 128製品。最初に速度を1行変更しておき、単価を30円と40円で交互に変更します。"],
 "dirty-256":["256行 ｜ 同じ単価変更","2台 × 128製品。変更されていない速度表をどう扱うかで費用が変わります。"],
 "dirty-2":["2行 ｜ 同じ単価変更","元の工場モデル。単価の変更前に速度を120にしました。"],
 "mixed":["2行 ｜ 前回の単価・速度の混合編集","32操作で、参照だけなら12回、厳密比較と自動版は各24回再利用。厳密比較は32行、自動は0行です。"],
 "varied":["3行 ｜ 4種類の混合編集","冒頭の工場の実験で使った操作列。厳密比較は4回、全根拠の自動版は24回再利用しました。"],
 "shift":["シフト終了の変更","生産能力を再利用して時間に依存する式を評価します。"],
 "unused":["未使用の速度変更","製品Aの生産中に、Bの速度だけを書き換えます。"],
 "active":["使用中の速度変更","毎回生産量を計算し直します。この場合、再利用のための作業は余分です。"]
};
const modes={Plain:"通常",Identity:"参照のみ",Exact:"厳密比較",RuntimeId:"ID取得",Auto:"自動",Hand:"手書き",Copy:"自動・複製",HandCopy:"手書き・複製",Share:"自動・共有",HandShare:"手書き・共有"};
const time=t=>t>=1e6?fmt(t/1e6,3)+" ms":fmt(t/1e3)+" µs";
if(storage.Copy && storage.Share){
 const out=$("storage");out.hidden=false;
 out.textContent="取り消し履歴を80件残すと？　4,096行の速度表を一度編集して単価を80回変更。現在分と履歴の配列は、通常・自動・複製で"+storage.Copy[0]+"個（参照の格納領域 "+fmt(storage.Copy[2])+" B）、共有では"+storage.Share[0]+"個（"+fmt(storage.Share[2])+" B）です。オブジェクト本体や他の履歴は含みません。共有すると配列の同一性が変わります。";
}
function display(){
 let key=$("case").value, r=runs[key], max=Math.max(...Object.values(r).map(a=>a[0]));
 $("reason").textContent=choices[key][1];
 let ratio=r.Auto[0]/r.Plain[0], count=r.Auto[8];
 $("summary").className="note"+(ratio>1?" warn":"");
 $("summary").textContent="自動版の処理時間は通常の "+fmt(ratio*100,1)+"%、手書きの "+fmt(100*r.Auto[0]/r.Hand[0],1)+"%。"+(ratio>1?"この条件では通常版の方が高速でした。":"");
 $("rows").replaceChildren();
 $("spread").textContent=count+" 組の時間の中央値です。以下は1組の操作数と最小〜最大です。";
 for(let [code,label] of Object.entries(modes)){
 let [t,bytes,n,hits,pairs,shares,lo,hi]=r[code];
 let tr=document.createElement("tr");tr.className=code.startsWith("Hand")?"hand":["Auto","Copy","Share"].includes(code)?"auto":"";
 tr.innerHTML="<td>"+label+"</td><td><i style='width:"+100*t/max+"%'></i></td><td>"+time(t)+"</td><td>"+fmt(bytes,0)+"</td><td>"+fmt(pairs/n)+"</td>";
 $("rows").append(tr);
 let s=document.createElement("div");s.textContent=label+"　"+fmt(n)+" 回　"+time(lo)+" 〜 "+time(hi);$("spread").append(s);
 }
}
for(let [key,[label]] of Object.entries(choices))$("case").add(new Option(label,key));
$("case").onchange=display;display();
</script></html>"""
payload = json.dumps([steps, scopes, plans, rows, storage], ensure_ascii=False).replace("<", "\\u003c")
Path(sys.argv[2]).write_text(html.replace("__DATA__", payload), encoding="utf8")
