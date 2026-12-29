"""python3 estimate.py results.txt Optimize-cost.html"""
import json, re, sys
from pathlib import Path

raw = Path(sys.argv[1]).read_text(encoding="utf-8")
if "Using official QuantConnect.Common 2.5.18356" not in raw or "active: FirstSegment, InvariantNumber" not in raw:
    raise SystemExit("Expected official QC build and both active optimizations")
data = {"plain": {}, "package": {}}
for line in raw.splitlines():
    if m := re.match(r"(plain|package): Rebuild ms=", line):
        section = data[m[1]]
    if m := re.fullmatch(r"(Line|Decimal) first ([\d.]+) us (\d+) B", line):
        section[m[1]] = [float(m[2]), int(m[3])]
    if m := re.fullmatch(r"(Line|Decimal) (same|vary) (consumer|hand) ([\d.]+) ns/op \[([\d.]+), ([\d.]+)\] ([\d.]+) B/op", line):
        section["".join(m.groups()[:3])] = list(map(float, m.groups()[3:]))
if any(len(rows) != 10 for rows in data.values()):
    raise SystemExit("Incomplete field/run.py output")
html = r'''<!doctype html>
<html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>何回で速くなる？ | Immutive.Optimize</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#f5f5ef;color:#17333c;font:15px/1.6 system-ui,sans-serif;font-variant-numeric:tabular-nums}
main{max-width:900px;margin:auto;padding:32px 18px}header,.row,.choices,.meter{display:flex;align-items:center;gap:10px;flex-wrap:wrap}header,.row{justify-content:space-between}
header{color:#006857;font-weight:750;letter-spacing:.05em}h1{font-size:clamp(24px,5vw,38px);margin:12px 0;letter-spacing:-.035em}h2{font-size:18px;margin:20px 0 8px}
button,input{font:inherit;color:inherit;border:1px solid #b2c4c1;background:white;border-radius:8px;padding:7px 12px}button{cursor:pointer}button:hover{border-color:#006857}
button[aria-pressed=true]{background:#006756;color:white;border-color:#006756}input{color:#14313d;width:9em;text-align:right;margin-left:.7em}
code{font-size:1.03em;color:#006756;overflow-wrap:anywhere}p{margin:10px 0}small,footer{font-size:13px}
section{margin-top:14px;padding:20px 24px;background:#14313d;color:#f6fcfc;border-radius:14px}section button{color:#163540;padding:4px 9px}
#delta{font-size:clamp(21px,4vw,30px);font-weight:bold;margin-top:14px;color:#8ee5ca}#delta.loss{color:#ffbc96}
.meter{display:grid;grid-template-columns:5em 1fr 7em;margin:9px 0}.meter span:last-child{text-align:right}.meter div{background:#314f59;height:11px;border-radius:4px}
i{display:block;background:#aec5d6;height:100%;border-radius:4px}#afterBar{background:#76d5bd}
table{width:100%;border-collapse:collapse;background:white;border-radius:10px}th,td{text-align:right;padding:10px;border-bottom:1px solid #dfe5e1}th:first-child{text-align:left}th{font-size:13px}
tr:nth-child(2){background:#def2e9}td small{display:block;color:#466370}footer{color:#425a63;line-height:1.7}
@media(max-width:600px){main{padding:18px 11px}section{padding:14px}.choices{gap:5px}button{padding:6px 8px}th,td{padding:8px 4px;font-size:12px}td small{font-size:10px}.meter{font-size:13px}}
</style>
<main>
<header><span>Immutive.Optimize</span><small>0.1.0-alpha.1　/　実験 #415</small></header>
<h1>何回呼ぶと、最適化が効く？</h1>
<div class="row">
<div class="choices" aria-label="処理" role="group"><button data-method="Line">メモの先頭行</button><button data-method="Decimal">金額の変換</button></div>
<div class="choices" aria-label="入力" role="group"><button data-mode="same">同じ値を繰り返す</button><button data-mode="vary">64 種類を順番に</button></div>
</div>
<p><code id="code"></code></p><p id="note"></p>
<section>
<div class="row"><label>呼び出し回数<input type="number" id="calls" min="1" max="1000000000" required value="100000"></label>
<div class="choices"><button data-count="1">初回だけ</button><button data-count="1000">千回</button><button data-count="1000000">100 万回</button></div></div>
<div aria-live="polite"><div id="delta"></div><div id="threshold"></div></div>
<div id="meters">
<div class="meter">通常<div><i id="beforeBar"></i></div><span id="before"></span></div>
<div class="meter">最適化後<div><i id="afterBar"></i></div><span id="after"></span></div>
</div>
<small>総時間の推定値 ＝ 初回 ＋（呼び出し回数 − 1）× 定常時の中央値</small>
</section>
<h2>実測値　<small>時間とスレッド上の割り当て</small></h2>
<table><thead><tr><th>方式</th><th>初回<br>µs</th><th>初回<br>B</th><th>定常時<br>ns / 回</th><th>定常時<br>B / 回</th></tr></thead><tbody id="results"></tbody></table>
<footer>
<p>定常時は 8,192 回ずつ、ウォームアップを3回行い、9回測定。時間は中央値と［第 1・第 3 四分位］、割り当ては平均です。手書きはパッケージありのプロセスで測り、初回は未測定です。割り当てはメモリの保持量とは異なります。</p>
<p>初回は元の DLL を先に呼んだ後、先頭行 → 金額の順に各 1 回測定しました。呼び出し側の JIT などを含み、金額の測定時には一部が初期化済みです。プロセス起動とビルドは含みません。入力や環境、測定のばらつきで分岐点は変わります。</p>
<p>.NET 10 Release・段階的コンパイル無効・単一スレッド。NLedger は #407 の 292 ファイルを無改変で再コンパイル。QuantConnect.Common は公式 NuGet 2.5.18356 の net10.0 DLL を使用。</p>
</footer></main>
<script>
const data=__DATA__, el=id=>document.getElementById(id), fmt=n=>n.toLocaleString("ja-JP",{maximumFractionDigits:3});
const time=x=>x>=1e9?fmt(x/1e9)+" 秒":x>=1e6?fmt(x/1e6)+" ms":x>=1000?fmt(x/1000)+" µs":fmt(x)+" ns";
let method="Line",mode="same";
const buttons=document.querySelectorAll("button");
for(const b of buttons)b.onclick=()=>{
  if(b.dataset.count)el("calls").value=b.dataset.count;
  if(b.dataset.method)method=b.dataset.method;
  if(b.dataset.mode)mode=b.dataset.mode;
  render();
};
el("calls").oninput=render;
function render(){
 for(const b of buttons)if(!b.dataset.count)b.setAttribute("aria-pressed",b.dataset.method===method||b.dataset.mode===mode);
 const line=method==="Line", key=method+mode;
 el("code").textContent=line?"text.GetFirstLine()":"QuantConnect.Parse.Decimal(text)";
 el("note").textContent=line?"「Memo 00」＋改行＋1,024 文字。文字列全体の分割を、最初の改行までの切り出しに置き換えます。":
 "「1200.3456」などを decimal に変換。128 文字以下ならスレッドごとに直前の 1 件を記憶し、同じ文字列が続くと変換を省けます。";
 const a=data.plain[method], b=data.package[method], x=data.plain[key+"consumer"], y=data.package[key+"consumer"];
 el("results").innerHTML=[["通常",a,x],["最適化後",b,y],["手書き",null,data.package[key+"hand"]]].map(([name,c,f])=>
 '<tr><th>'+name+'</th><td>'+(c?fmt(c[0]):"—")+'</td><td>'+(c?fmt(c[1]):"—")+'</td><td>'+fmt(f[0])+'<small>［'+fmt(f[1])+' ～ '+fmt(f[2])+'］</small></td><td>'+fmt(f[3])+'</td></tr>').join("");
 const n=el("calls").valueAsNumber, valid=el("calls").validity.valid;
 el("meters").hidden=!valid;
 if(!valid){el("delta").textContent="1 ～ 10 億の整数を入力してください";el("threshold").textContent="";return}
 // Integer tenths of a nanosecond. Strictly faster, not a tie.
 const cold=Math.round((b[0]-a[0])*10000), saving=Math.round((x[0]-y[0])*10);
 const gap=(saving*(n-1)-cold)/10;
 el("delta").className=gap<0?"loss":"";
 el("delta").textContent=fmt(n)+" 回の推定　"+(gap===0?"同じ時間":time(Math.abs(gap))+(gap>0?" 短縮":" 増加"));
 el("threshold").textContent=saving>0?"推定で通常より速くなるのは "+fmt(Math.max(1,Math.floor(cold/saving)+2))+" 回目以降":
 cold>=0?"この条件では、回数を増やしても通常より速くなりません。":
 saving===0?"初回の差だけ最適化後が速い見積もりです。":"推定で最適化後が速いのは "+fmt(Math.ceil(cold/saving))+" 回目まで";
 const before=a[0]*1000+(n-1)*x[0], after=b[0]*1000+(n-1)*y[0];
 for(const [id,t] of [["before",before],["after",after]]){
  el(id).textContent=time(t);el(id+"Bar").style.width=t/Math.max(before,after,1)*100+"%";
 }
}
render();
</script></html>'''
Path(sys.argv[2]).write_text(html.replace("__DATA__",json.dumps(data)),encoding="utf-8")
