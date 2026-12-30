"""Build an offline report from captured process output. No simulation of timing."""
import json
import statistics
import sys
from pathlib import Path

# Each entry explains one actual timed case, including intentionally rejected rewrites.
groups = {
    "工場の編集": {
        "editor-price": ("電力単価だけ", "編集履歴と入力検証を通し、プレビューのうち単価に関係する式だけを計算します。"),
        "editor-mixed": ("単価 ＋ 速度 ｜ 配列の同一性", "単価変更の一部で、値が同じ速度表が組み直されます。参照が変わると再計算します。"),
        "editor-mixed-exact": ("同じ編集 ｜ 中身も照合", "速度表が別物でも ID・製品コード・速度の全ビットが同じなら再利用します。表が大きいほど照合費用も増えます。"),
        "editor-speed": ("速度だけ変更", "生産量が変わりうるので、毎回計算し直します。キャッシュに保存する費用が残ります。")
    },
    "工場の計算": {
        "factory-recheck": ("単価変更 ｜ 不変性のみ", "前回の設備やシフトを再利用できます。モデル全体の検証は毎回行います。"),
        "factory-price": ("単価変更 ｜ 検証規則も利用", "設備などが同じなら電力単価の範囲と小数桁だけを確認。結果の工程一覧は呼び出しごとに新しく作ります。"),
        "factory-products": ("製品名の変更", "製品表は検証に必要です。再検証が通れば、生産量と電力量を再利用できます。"),
        "factory-mixed": ("単価 ＋ 速度", "入力を用意してから計算関数だけを測ります。実際の編集操作を含めた結果とは異なります。"),
        "factory-speed": ("速度だけ変更", "設備の能力を毎回求め直します。"),
        "factory-cold": ("毎回新規セッション", "前回の結果がない場合の計算と保存費用です。")
    },
    "Math.NET": {
        "math-lu": ("64 × 64 ｜ 不変の係数行列", "係数を ValueArray<double> で保持。右辺だけが変わると LU 分解を再利用します。答えは毎回新しいベクトルです。"),
        "math-lu-mutable": ("同じ内容 ｜ 書き換え可能な配列", "自動版は元の処理へ戻ります。手書き版は同時書き込みがない前提で、全係数のビットを控えと照合します。"),
        "math-lu-checked": ("配列 ｜ 呼び出し中の変更なし", "追加の前提のもと、自動版も全係数を照合できます。不変の入力ならこの走査を省けます。"),
        "math-lu-update": ("係数を毎回変更", "保持は直近の1件です。2つの行列を行き来するため、分解を毎回作り直します。"),
        "math-lu-cold": ("毎回新規セッション", "入力は事前に作成。分解の準備を毎回含めます。"),
        "math-spline": ("2,048 点の線形補間", "毎回 x と y のコピーから補間器を作る式を認識。不変のデータが同じなら補間器を使い回します。")
    },
    "ValueCollections": {
        "sets-sparse": ("少数の ID ｜ 整列済み集合", "4,096 件の集合に 8〜9 件が含まれるかを判定。比較規則を確認し、小さい側から木を検索します。"),
        "sets-mutable": ("同じ照会 ｜ 可変配列", "自動版は未知の列挙をそのまま通します。手書きは照会中に変わらない配列を前提にしています。"),
        "sets-array": ("少数の ID ｜ 不変配列", "重複があり得るので件数だけでは判断せず、各 ID を木で探します。"),
        "sets-dense": ("大きさが近い集合", "両方の並び方と等価性を確認して、2列を順に照合します。"),
        "sets-size": ("件数が違う集合の一致判定", "重複のない集合で比較規則も同じなら、件数が違う時点で不一致です。"),
        "sets-array-long": ("32,768 件 ｜ 件数判断を無効化", "木を繰り返し検索する方式を強制。重複が多いと一時メモリは減っても処理時間が増えます。"),
        "sets-array-guard": ("同じ32,768件 ｜ 件数判断あり", "自動版は元のハッシュ方式へ戻ります。手書きは容量を指定してハッシュ表を作る専用版です。"),
        "sets-cold": ("集合の準備も含む", "照会1回のために両方の木を作ります。構築費用を含めた差を確認できます。")
    },
    "明細の合計": {
        "delta-edit": ("100万件 ｜ 1件を更新", "最初の集計を終えた後、同じリストからの SetItem を検出。変更前の点数を引き、変更後を加えます。3か所を順番に変更・復元します。"),
        "delta-same": ("4,096 件 ｜ 同じ入力", "同一の不変リストで、純粋性を確認した集計の成功結果を読みます。"),
        "delta-external": ("4,096 件 ｜ 別のリスト", "直前にどう更新したか分からないため全件を走査。手書きは専用の foreach で集計します。"),
        "delta-cold": ("4,096 件 ｜ 毎回新規セッション", "結び付け済みの計算からセッションを作って初回集計します。自動版は実験用のリフレクションも含みます。")
    }
}

rows, steps, bind_ms = {}, [], None
for line in Path(sys.argv[1]).read_text(encoding="utf-8").splitlines():
    if line.startswith("BIND "):
        bind_ms = float(line.split()[1].replace(",", "."))
    if line.startswith("RUN,"):
        _, name, mode, n, ns, size, digest, data = line.split(",")
        values = list(map(float, data.split()))
        if (len(values)!=7 or statistics.median(values)!=float(ns) or
                mode in rows.setdefault(name, {})):
            raise ValueError(line)
        rows[name][mode] = [float(ns), float(size), int(n), min(values), max(values), digest]
    if line.startswith("STEP,"):
        step = line.split(",")[1:]
        if len(step)!=9:
            raise ValueError(line)
        steps.append(step)
expected = {name for cases in groups.values() for name in cases}
if set(rows)!=expected or len(steps)!=9 or bind_ms is None:
    raise ValueError((set(rows)^expected, steps))
for case in rows.values():
    if set(case)!={"plain","auto","hand"} or len({r[-1] for r in case.values()})!=1:
        raise ValueError(case)
html = r"""<!doctype html><html lang="ja"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>何を再計算する？ · Immutive 440</title>
<style>
*{box-sizing:border-box}body{background:#f2f4f6;color:#142e48;font:15px/1.7 system-ui,sans-serif;margin:0;font-variant-numeric:tabular-nums}
main{width:min(940px,100%);margin:auto;padding:24px}h1{letter-spacing:-.045em;font-size:clamp(24px,4.7vw,39px);margin:12px 0 0}
h2{margin:0;font-size:20px}p{margin:8px 0}article,section{margin:20px 0;padding:24px 28px;background:white;border-radius:18px;border:1px solid #d4dee4}
header,.row,nav,.keys{display:flex;align-items:center;gap:8px;flex-wrap:wrap}header,.row{justify-content:space-between}header{font-weight:700;letter-spacing:.06em}
.muted,small,summary,footer{color:#4c627a;font-size:13px}small{display:block}button,select{font:inherit;color:inherit;border:1px solid #b7c8d4;background:#fff;cursor:pointer;border-radius:8px;padding:7px 12px;max-width:100%}
button:focus-visible,select:focus-visible,summary:focus-visible{outline:3px solid #e29438;outline-offset:2px}button:hover{border-color:#006252}button:disabled{opacity:.45;cursor:default}
button[aria-pressed=true],.main{color:white;background:#123e58;border-color:#123e58}
nav{margin:14px 0;gap:6px}nav button{flex:auto;font-size:14px;padding:8px 6px}
section select{width:100%;font-weight:600}
#steps{display:grid;grid-template-columns:repeat(9,1fr);gap:4px;margin:14px 0}
#steps button{padding:3px 0}#steps button[aria-pressed=true]{background:#006958}
#values{display:grid;grid-template-columns:repeat(4,1fr);gap:10px}
#values div{border:1px solid #dae4e9;background:#f6f9fc;padding:10px 14px;border-radius:9px}
#values strong{font-size:clamp(18px,2.7vw,25px);overflow-wrap:anywhere}
#explain,.callout{border-radius:10px;background:#e5f5ed;color:#005c4c;padding:12px 15px;margin:12px 0}
#explain.wait,.loss{background:#fff2df;color:#824100}
#explain b{display:block}#explain p{margin:4px 0 0}
table{width:100%;border-collapse:collapse;margin:12px 0}td,th{padding:10px 5px;text-align:right;border-bottom:1px solid #dfebf1}
th{font-size:14px}td:first-child,th:first-child{text-align:left}td:nth-child(2){width:36%}tr:nth-child(2) td{font-weight:750;color:#006958}
i{display:block;height:10px;border-radius:2px;background:#9eafbd;min-width:1px}tr:nth-child(2) i{background:#008675}tr:nth-child(3) i{background:#886aa9}
summary{cursor:pointer;font-weight:700}#spread{overflow-wrap:anywhere}details{border-top:1px solid #d7e4ec;margin-top:16px;padding-top:10px}
footer{margin-bottom:14px}
@media(max-width:650px){main{padding:14px 9px}article,section{padding:16px 12px}#values{grid-template-columns:1fr 1fr;gap:6px}#values div{padding:8px}th,td{font-size:12px;padding:7px 2px}td:nth-child(2){width:16%}nav{display:grid;grid-template-columns:1fr 1fr}select,button{font-size:14px}h2{font-size:18px}}
</style>
<main>
<header>Immutive <span class="muted">研究 #440　/　.NET 10</span></header>
<h1>どこまで再計算を省ける？</h1>
<p>実際の工場エディターの操作をたどり、どんな情報があれば前の結果を使えるか確かめます。</p>
<article>
<div class="row"><h2 id="title"></h2><div class="keys"><button id="prev">← 前</button><button class="main" id="next">次の操作 →</button></div></div>
<div id="steps" aria-label="操作記録の選択"></div>
<div id="values" aria-live="polite"></div>
<div id="explain" aria-live="polite"></div>
<small>実際の C# の実行記録を再生します。速度は充填工程の本数/分。包装工程は110本/分、正味480分、消費電力量は120 kWhです。電力費は小数点以下6桁まで表示します。</small>
</article>
<section>
<div class="row"><h2>通常・自動・手書きの実測</h2><span class="muted" id="num"></span></div>
<nav id="groups"></nav>
<select id="case" aria-label="入力と保証の選択"></select>
<p id="reason"></p>
<div class="callout" id="summary" aria-live="polite"></div>
<table><thead><tr><th>方式</th><th></th><th>時間 / 回</th><th>割当 B / 回</th></tr></thead><tbody id="rows"></tbody></table>
<p class="muted" id="caveat"></p>
<details><summary>測定範囲とばらつき</summary><div id="spread" class="muted"></div>
<p class="muted">.NET 10 Release、Linux x64、1つの仮想CPUに固定。各方式を慣らして実行順を変えた7組の中央値です。短い処理は同じ入力列を繰り返し、1回当たりに換算しました。割当は計測スレッドの値です。コード生成、JIT、各条件で事前に用意したデータの作成は計測外です。小さな差は実行環境で変わります。</p></details>
</section>
<footer>この試作は、認識できる計算式・型・比較規則・事例の版を限定しています。入力の不変性や比較規則など、必要な条件を確認できない場合は、元の処理を実行します。表示操作による再計測は行いません。</footer>
</main>
<script>
const [groups,data,steps,bindMs]=__DATA__;
const $=id=>document.getElementById(id);
const fmt=(n,d=2)=>Number(n).toLocaleString("ja-JP",{maximumFractionDigits:d});
const time=n=>n<1000?fmt(n)+" ns":n<1e6?fmt(n/1e3,3)+" µs":fmt(n/1e6,3)+" ms";
const names=["初期状態","単価を 40 に変更","充填速度を 120 に変更","単価を 45 に変更","速度欄を 120.00 に変更","単価欄に文字を入力","単価を 50 に訂正","訂正を元に戻す","訂正をやり直す"];
const why=["単価30 × 120 kWh ÷ 48,000本。まず生産量と電力量を求めます。","単価は最後の式でだけ使います。生産量と電力量はそのままです。","充填能力が包装能力を超えたため、包装の速さで日産量が決まります。","速度の編集後は、同じ内容の速度表でも別配列になります。中身が厳密に一致すれば、生産量を求め直す必要はありません。","この操作では入力の表示が変わり、内部の値は維持されます。数値が等しくても内部の小数桁が違う場合は再計算します。","単価は数値である必要があります。エラーを表示し、直前の正常なプレビューを保持します。","入力を受理しました。新しい単価を使って電力費だけを求め直せます。","無効な入力と、訂正前の正常なプレビューが復元されます。","単価50での計算結果に戻ります。"];
let index=0;
steps.forEach((s,i)=>{let b=document.createElement("button");b.textContent=i+1;b.title=names[i];b.setAttribute("aria-label",names[i]);b.onclick=()=>show(i);$("steps").append(b)});
function show(i){
 index=i;let [,price,speed,held,out,energy,cost,identity,exact]=steps[i];
 $("title").textContent=(i+1)+" / 9　"+names[i];
 [...$("steps").children].forEach((b,k)=>b.setAttribute("aria-pressed",k===i));
 $("prev").disabled=i===0;$("next").textContent=i===8?"最初に戻る":"次の操作 →";
 $("values").replaceChildren();
 for(let [label,value] of [["単価入力（円/kWh）",price],["充填速度",speed],["日産量（本）",fmt(out)],["電力費（円/本）",fmt(cost,6)]]){
 const box=document.createElement("div"),caption=document.createElement("small"),v=document.createElement("strong");
 caption.textContent=label;v.textContent=value;box.append(caption,v);$("values").append(box)}
 const state=held==="1"?"入力エラー ｜ 更新保留":exact==="0"?"生産量と電力量を計算":identity==="1"?"同じ速度表を再利用":"速度表の中身を照合して再利用";
 $("explain").className=held==="1"?"wait":"";
 $("explain").innerHTML="<b>"+state+"</b><p>"+why[i]+"</p>";
}
$("prev").onclick=()=>show(Math.max(0,index-1));$("next").onclick=()=>show((index+1)%9);show(0);
const labels=["通常","自動","手書き"];
let area;
function select(name){
 area=name;[...$("groups").children].forEach(b=>b.setAttribute("aria-pressed",b.textContent===name));
 $("case").replaceChildren();
 for(const [key,[label]] of Object.entries(groups[area]))$("case").add(new Option(label,key));
 update();
}
function update(){
 const key=$("case").value,values=["plain","auto","hand"].map(k=>data[key][k]);
 const [before,after,manual]=values.map(x=>x[0]),max=Math.max(before,after,manual);
 $("reason").textContent=groups[area][key][1];
 $("summary").className="callout"+(after>before?" loss":"");
 $("summary").textContent="自動の処理時間は通常の "+fmt(100*after/before,4)+"%、手書きの "+fmt(100*after/manual,1)+"%";
 $("rows").innerHTML=values.map(([ns,bytes],i)=>"<tr><td>"+labels[i]+"</td><td><i style='width:"+100*ns/max+"%'></i></td><td>"+time(ns)+"</td><td>"+fmt(bytes)+"</td></tr>").join("");
 $("spread").innerHTML=values.map(([,,n,lo,hi],i)=>"<p>"+labels[i]+"　1組 "+fmt(n)+" 回　"+time(lo)+" 〜 "+time(hi)+"</p>").join("");
 $("caveat").textContent=({
 "工場の編集":"Editor.Set から履歴・検証・プレビュー更新まで。ブラウザー描画は含みません。単価と速度の混在では32編集中、参照の比較だけで12回、中身も見ると24回再利用できました。",
 "工場の計算":"実際の Factory.Calculate と同じモデルです。生成した処理は、この事例の検査済みの版だけが対象です。",
 "Math.NET":"MathNet.Numerics 5.0.0 のマネージド実装。値の違う右辺でも解き直し、返すベクトルは共有しません。行列の係数と補間データは事前に用意しました。",
 "ValueCollections":"ValueSortedSet<int> に対する実際の6種類の判定を対象に、比較規則も確認しています。手書きは条件に特化した実装です。",
 "明細の合計":"前回と同じリストからの1件更新でだけ差分を適用します。この試作では最初に Roslyn の解析・コンパイルと JIT に別途 "+fmt(bindMs/1000,3)+" 秒かかりました。"
 })[area];
}
$("num").textContent=Object.keys(data).length+" 条件";
for(const name of Object.keys(groups)){let b=document.createElement("button");b.textContent=name;b.onclick=()=>select(name);$("groups").append(b)}
$("case").onchange=update;select(Object.keys(groups)[0]);
</script></html>"""
payload = json.dumps([groups, rows, steps, bind_ms], ensure_ascii=False).replace("<", "\\u003c")
Path(sys.argv[2]).write_text(html.replace("__DATA__", payload), encoding="utf-8")
