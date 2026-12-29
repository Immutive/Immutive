"""python3 render.py [REPORT.md [REPORT.html]]  —  Pandoc 3, no web dependencies."""
import html
from pathlib import Path
import re
import subprocess
import sys


def render(source):
    body = subprocess.run(
        ["pandoc", "--from=gfm", "--to=html5", "--wrap=none", str(source)],
        check=True, text=True, encoding="utf-8", stdout=subprocess.PIPE,
    ).stdout
    if body.count("<!--CALC-->") != 1:
        raise ValueError("REPORT.md に <!--CALC--> が 1 箇所必要です")
    plain = lambda s: html.escape(html.unescape(re.sub(r"<[^>]*>", "", s)))
    title = plain(re.search(r"<h1[^>]*>(.*?)</h1>", body, re.S)[1])
    links = []

    def heading(match):
        tag, anchor, label = match.groups()
        if tag == "h2":
            number, _, text = plain(label).partition("　")
            if text:
                label = label.replace(number + "　", f'<span class="num">{number}</span>', 1)
                text = f'<span>{number}</span><b>{text}</b>'
            links.append(f'<a href="#{anchor}">{text or number}</a>')
        return (f'<{tag} id="{anchor}">{label}'
                f'<a class="anchor" href="#{anchor}" aria-label="この節へのリンク">#</a></{tag}>')

    def table(match):
        cells = len(re.findall(r"<th[ >]", match[0]))
        return (f'<div class="scroll" role="region" aria-label="比較表" tabindex="0" '
                f'style="--w:{min(65, 12*cells)}rem">{match[0]}</div>')

    body = re.sub(r'<(h[23]) id="([^"]+)">(.*?)</\1>', heading, body, flags=re.S)
    body = re.sub(r"<table\b.*?</table>", table, body, flags=re.S)
    return (PAGE.replace("@TITLE@", title).replace("@TOC@", "\n".join(links))
            .replace("@BODY@", body.replace("<!--CALC-->", CALC)))


CALC = """
<section class="calc" aria-labelledby="calc-title">
<h3 id="calc-title">何件の手戻りを防げば、追加時間を回収できるか</h3>
<p>入力値は仮定です。検証時間には実測値を初期設定しています。並行作業で吸収できる時間は差し引いてください。</p>
<form id="cost" autocomplete="off">
<div class="inputs">
<label>対象の変更数（回）<input name="n" type="number" min="1" value="10" required></label>
<label>初期作業（分）<input name="setup" type="number" min="0" step="any" value="30" required></label>
<label>維持作業（分／変更）<input name="maint" type="number" min="0" step="any" value="2" required></label>
<label>防げる手戻り（件）<input name="saved" type="number" min="0" step="any" value="1" required></label>
<label>手戻り（分／件）<input name="redo" type="number" min="0" step="any" value="30" required></label>
<label>追加の待ち時間（秒／変更）<input name="wait" type="number" min="0" step="any" value="0.715" required></label>
</div>
<div class="options">
<label>待ち時間の設定
<select name="preset">
<option value="0.715">Z3　0.715 秒</option>
<option value="19.252">Pulse　19.252 秒</option>
<option value="">自由入力</option>
</select></label>
<button type="reset">初期値に戻す</button>
</div>
<p class="note">Z3 は実測 4.28955 秒を 6 で割った概算、Pulse は 1 回の実測です。対象と工程が異なるため、両者の速度比較には使えません。</p>
<output aria-live="polite" aria-atomic="true">
<span>差し引きの時間<strong id="balance">20.12 分の追加</strong><small id="hours">約 0.335 時間の追加</small></span>
<span>回収に必要な手戻り削減<strong id="minimum">2 件</strong><small id="expense">追加負担 50.12 分</small></span>
</output>
<noscript>初期値の試算を表示しています。再計算には JavaScript が必要です。</noscript>
</form>
<p class="note">削減時間 ＝ 防げる件数 × 手戻り時間 − 追加負担<br>
追加負担 ＝ 初期作業 ＋ 変更数 ×（維持作業 ＋ 追加の待ち時間 ÷ 60）</p>
</section>"""

PAGE = """<!doctype html>
<html lang="ja">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>@TITLE@</title>
<style>
*{box-sizing:border-box}
:root{--ink:#192f38;--muted:#536770;--teal:#076c60;--line:#d8e2e1;--mint:#e8f5f0;
  font:16px/1.86 "Hiragino Sans","Yu Gothic UI",Meiryo,"Noto Sans CJK JP",sans-serif;color:var(--ink);background:#fff}
body{margin:0}
a{color:var(--teal);text-underline-offset:.21em;text-decoration-thickness:1px;overflow-wrap:anywhere}
a:hover{text-decoration-thickness:2px}
:focus-visible{outline:3px solid #b77b13;outline-offset:3px}
header{border-top:4px solid var(--teal);border-bottom:1px solid var(--line)}
.bar,.layout{width:min(94%,1350px);margin:auto}
.bar,.options{display:flex;align-items:center;justify-content:space-between;gap:1em;flex-wrap:wrap}
.bar{padding:.9rem 0}
.brand{display:flex;align-items:center;gap:.9rem;color:var(--ink);text-decoration:none;font-size:.9rem;letter-spacing:.05em}
.brand b{font:bold 1.35rem Arial,sans-serif;letter-spacing:-.045em;color:var(--teal);padding-right:.9rem;border-right:1px solid var(--line)}
.layout{display:grid;grid-template-columns:clamp(13rem,19vw,17rem) minmax(0,1fr);gap:clamp(2rem,4vw,4.8rem);padding:2.6rem 0 6rem}
nav{position:sticky;top:1.5rem;align-self:start;max-height:92vh;overflow:auto;line-height:1.55;font-size:.88rem}
summary{font-weight:700;letter-spacing:.09em;padding:.45rem .6em .7rem;cursor:pointer}
nav a{display:flex;gap:.8em;border-left:2px solid var(--line);text-decoration:none;color:var(--muted);padding:.64rem .8rem}
nav b{font-weight:500}
nav span{flex:none;white-space:nowrap}
nav span,.num{font:600 .85rem/1.65 ui-monospace,monospace;color:var(--teal)}
nav a[aria-current],nav a:hover{background:var(--mint);border-color:var(--teal);color:#064e43}
main>p:first-of-type a{white-space:nowrap}
main{min-width:0;overflow-wrap:anywhere;line-break:strict}
h1,h2,h3,h4{line-height:1.5;text-wrap:pretty;scroll-margin-top:1.2rem}
h1{font-size:clamp(1.65rem,2.7vw,2.55rem);line-height:1.4;letter-spacing:-.028em;margin:0 0 1.2rem}
h2{border-top:1px solid var(--line);padding-top:1.25rem;margin:2.8rem 0 1rem;font-size:clamp(1.32rem,2vw,1.75rem)}
.num{display:inline-block;font-size:.8em;margin-right:.7em;vertical-align:.07em}
h3{font-size:1.17rem;margin:1.9rem 0 .75rem}
h4{margin-bottom:.4rem}
.anchor{font:400 .77em ui-monospace,monospace;text-decoration:none;padding:.4em;color:#688477}
p,li{max-width:60rem}
p{margin:.8rem 0}
ul,ol{padding-left:1.55rem}
li+li{margin-top:.4rem}
blockquote{margin:1rem 0;padding:.45rem 1.2rem;background:#f3f8f7;border-left:3px solid var(--teal)}
code,pre{font-family:ui-monospace,SFMono-Regular,Consolas,"Noto Sans Mono CJK JP",monospace}
code{font-size:.9em;color:#154e58;background:#f1f5f5;border-radius:.25rem;padding:.04em .26em}
pre{padding:1rem 1.2rem;line-height:1.6;border-radius:.4rem;background:#13333a;overflow:auto}
pre code{padding:0;background:none;color:#f1fcfa}
.scroll{overflow-x:auto;margin:1.15rem 0 1.45rem;border:1px solid var(--line);border-radius:.45rem}
table{border-collapse:collapse;width:100%;min-width:min(var(--w),max(100%,44rem));font-size:.9rem;line-height:1.75}
th,td{text-align:left;vertical-align:top;padding:.75em .85em;border-bottom:1px solid var(--line)}
th{background:#e7f0ef;color:#193f44}
td:first-child{font-weight:600;color:#204951}
tr:nth-child(even) td{background:#f8faf9}
tbody tr:last-child td{border:0}
tr:hover td{background:#eef7f3}
.calc{border:1px solid #b8d8ce;background:#f4faf7;border-radius:.7rem;padding:clamp(1rem,2vw,1.7rem);margin:1.7rem 0}
.calc h3,.calc p:last-child{margin:0}
.inputs,output{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:1rem}
.inputs{margin:1.2rem 0}
label,button,input,select{font:inherit;font-size:.91rem;color:inherit}
label{font-weight:600}
input,select,button{padding:.5rem .7rem;border-radius:.35rem;border:1px solid #9eafae;background:white;line-height:1.45;min-height:2.6rem}
input{display:block;margin-top:.3em;width:100%;font:500 1rem/1.35 ui-monospace,monospace}
input:invalid{border-color:#b55c39}
select{margin-left:.5rem;max-width:100%}
button{cursor:pointer;font-weight:600;color:var(--teal)}
button:hover{background:var(--mint)}
.note,small{display:block;color:var(--muted);font-size:.84rem;line-height:1.7}
output{grid-template-columns:1fr 1fr;border-block:1px solid #b8d8ce;padding:1rem 0;margin:1rem 0;font-size:.9rem}
output strong{display:block;font-size:clamp(1.25rem,2vw,1.6rem);font-variant-numeric:tabular-nums;color:var(--teal)}
#balance[data-loss]{color:#94431d}
@media(max-width:980px){
.layout{display:block;padding:0 0 4rem}
nav{top:0;z-index:2;background:white;max-height:66vh;border-bottom:1px solid var(--line);margin-bottom:1.5rem}
summary{padding:.7rem .2rem}
h2,h3,h4{scroll-margin-top:4rem}
}
@media(max-width:680px){
main>.scroll:first-of-type table{min-width:0;table-layout:fixed}
main>.scroll:first-of-type td{padding:.7em;font-size:.85rem}
.scroll[data-wide]::before{content:"表は横にスクロールできます";display:block;padding:.35em .9em;color:var(--muted);font-size:.78rem}
.bar,.layout{width:91%}
.bar{padding:.6rem 0}
.brand{gap:.55rem;font-size:.78rem}
.brand b{font-size:1.17rem;padding-right:.55rem}
.inputs,output{grid-template-columns:1fr 1fr;gap:.75rem}
.inputs label{display:flex;flex-direction:column;justify-content:space-between;font-size:.83rem}
select{display:block;margin:.3rem 0 0}
.options{align-items:end;gap:.6rem}
.calc button{font-size:.84rem}
output{grid-template-columns:1fr}
}
@page{size:A4;margin:16mm}
@media print{
:root{font-size:10pt;line-height:1.65;color:black}
header,nav,.anchor,button{display:none}
.layout{display:block;width:auto;padding:0}
h1{font-size:20pt}h2{font-size:15pt;margin-top:1.5rem}
h1,h2,h3,h4{break-after:avoid}
.scroll,pre{overflow:visible}
table{min-width:0;font-size:8.4pt;line-height:1.45}
th,td{padding:.45em}
tr,.calc,blockquote{break-inside:avoid}
pre{white-space:pre-wrap;background:none;border:1px solid #aaa}
pre code,code{color:inherit}
.inputs{grid-template-columns:repeat(3,1fr)}
output{grid-template-columns:1fr 1fr}
input,select{appearance:none;border:none;padding:0;min-height:1em;background:none}
}
</style>
<body id="top">
<header><div class="bar">
<a class="brand" href="#top"><b>Immutive</b>技術調査</a>
<button type="button" onclick="window.print()">印刷</button>
</div></header>
<div class="layout">
<nav aria-label="目次"><details open><summary>目次</summary>@TOC@</details></nav>
<main>@BODY@</main>
</div>
<script>
const toc = document.querySelector("details"), links = [...toc.querySelectorAll("a")];
const small = matchMedia("(max-width:980px)");
function fit(){toc.open = !small.matches}
fit(); small.addEventListener("change",fit);
const sections = [...document.querySelectorAll("main h2")];
function update(){
  const current = sections.filter(s=>s.getBoundingClientRect().top <= 100).length-1;
  links.forEach((link,i)=>{
    if(i===current) link.setAttribute("aria-current","location");
    else link.removeAttribute("aria-current");
  });
}
links.forEach(a=>a.addEventListener("click",fit));
addEventListener("scroll", update, {passive:true}); update();

function markTables(){
  document.querySelectorAll(".scroll").forEach(el=>el.toggleAttribute("data-wide",el.scrollWidth > el.clientWidth+1));
}
addEventListener("resize",markTables);
document.fonts.ready.then(markTables);

const form = document.getElementById("cost"), fields = form.elements;
const fmt = (n,digits=2) => n.toLocaleString("ja-JP",{maximumFractionDigits:digits});
const set = (id,s) => document.getElementById(id).textContent = s;
function compute(){
  const [n,setup,maint,saved,redo,wait] = ["n","setup","maint","saved","redo","wait"].map(k=>fields[k].valueAsNumber);
  const expense = setup+n*(maint+wait/60), net = saved*redo-expense;
  if(!form.checkValidity() || !Number.isFinite(net)){
    set("balance","入力値を確認してください"); set("minimum","—"); set("hours",""); set("expense",""); return;
  }
  const kind = net>0?"削減":"追加";
  const min = expense===0 ? 0 : Math.ceil(expense/redo);
  document.getElementById("balance").toggleAttribute("data-loss", net<0);
  set("balance",net===0?"差し引き 0 分":fmt(Math.abs(net),Math.abs(net)<.01?5:2)+" 分の"+kind);
  set("hours",net===0?"0 時間":"約 "+fmt(Math.abs(net)/60,Math.abs(net)<.1?6:3)+" 時間の"+kind);
  set("minimum",Number.isFinite(min)?fmt(min)+" 件":"回収できません");
  set("expense","追加負担 "+fmt(expense)+" 分");
}
form.addEventListener("input",e=>{
  if(e.target===fields.wait) fields.preset.value="";
  if(e.target===fields.preset && fields.preset.value) fields.wait.value=fields.preset.value;
  compute();
});
form.addEventListener("reset",()=>requestAnimationFrame(compute));
form.addEventListener("submit", e=>e.preventDefault());
compute();
</script>
</body></html>
"""

if __name__ == "__main__":
    src = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).with_name("REPORT.md")
    dst = Path(sys.argv[2]) if len(sys.argv) > 2 else src.with_suffix(".html")
    dst.write_text(render(src), encoding="utf-8")
    print(dst)
