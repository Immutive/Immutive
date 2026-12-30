"""Build a standalone, offline comparison of the #552 trials with an editable inventory example."""
import csv
import json
from pathlib import Path
from statistics import median

rows = list(csv.DictReader(Path('results.csv').open()))
scenarios = ['late', 'first', 'none']
sizes = ['16', '4096', '1000000']
methods = ['scan','immutable','hand']
data = {}
if len(rows) != 135:
    raise ValueError('Expected 5 rounds × 3 inputs × 3 scenarios × 3 methods')
for size in sizes:
    for scenario in scenarios:
        results = []
        for method in methods:
            sample = [r for r in rows if r['method'] == method and r['rows'] == size]
            subset = sorted([r for r in sample if r['scenario'] == scenario], key=lambda r: int(r['round']))
            if [r['round'] for r in subset] != list('12345'):
                raise ValueError(subset)
            results.append(dict(
                retained=median(int(r['retained_B']) for r in sample),
                alloc=median(float(r['edit_alloc_B']) for r in subset),
                build=[float(r['build_ns']) for r in subset],
                time=[float(r['edit_ns']) for r in subset]))
        data[size+scenario] = results

html = r"""<!doctype html>
<html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>途中で在庫が足りなくなるのはいつ？ | Immutive.PrefixSums</title>
<style>
*{box-sizing:border-box}body{background:#f2f5f4;color:#112b40;font:16px/1.65 system-ui,sans-serif;margin:auto;max-width:1080px;padding:3vw;font-variant-numeric:tabular-nums}
h1{font-size:clamp(1.55rem,4vw,2.4rem);line-height:1.35;margin:.55rem 0 1rem}h2{font-size:1.15rem;margin:0 0 .7rem}
header{border-top:5px solid #136957;padding-top:1rem}small,summary{color:#425d70}summary{cursor:pointer}
section,.controls{display:flex;flex-wrap:wrap;gap:1rem;margin:1rem 0}article{flex:1;min-width:min(330px,100%);background:white;border:1px solid #d1deda;border-radius:12px;padding:clamp(.8rem,2vw,1.5rem)}
label{display:flex;flex-direction:column;gap:.25rem;font-size:.9rem;font-weight:600}
select,input,button{background:#fff;color:inherit;border:1px solid #79928e;border-radius:6px;padding:.55rem;font:inherit}
button{cursor:pointer;background:#e4f5ef;padding:.35rem .85rem}input[type="number"]{width:7rem}input[type="range"]{max-width:100%;accent-color:#136957}select{max-width:100%}
pre{overflow:auto;background:#f3f5f6;font-size:.92rem;padding:.75rem;line-height:1.45}strong,b{color:#106450}b.bad{color:#aa3d21}
svg{width:100%;display:block;margin:.5rem auto}table{width:100%;border-collapse:collapse;font-size:.94rem}td,th{padding:.55rem .45rem;text-align:right;white-space:nowrap;border-bottom:1px solid #dfe5e1}td:first-child,th:first-child{text-align:left}
tr.active{background:#e6f4ee}.head{display:flex;justify-content:space-between;align-items:baseline;gap:.5rem;flex-wrap:wrap}a{color:#126082}i{display:block;height:10px;border-radius:3px;margin:.3rem 0 .8rem}.status{margin:.7rem 0;padding:.7rem;background:#eff5f4}
</style>
<header><small>IMMUTIVE　/　PREFIXSUMS　 ·　#552　ローカル試作</small>
<h1>途中で在庫が足りなくなるのはいつ？</h1>
入庫8個、出庫9個、入庫5個。最後に4個残っていても、2件目の直後は負の在庫です。出庫数を直して、途中の残高を確かめてください。</header>
<section><article><div class="head"><h2>出庫数を訂正する</h2><button id="fix">3個に訂正</button></div>
<label>出庫数　<output id="qty" for="out"></output><input type="range" id="out" min="1" max="12" value="9"></label>
<svg role="img" aria-label="3件の入出庫後の在庫" id="graph" viewBox="0 0 340 182"></svg>
<div id="message" aria-live="polite"></div></article>
<article><h2>同じ操作を C# で書くと</h2>
<pre id="code"></pre>
初期の在庫は0個。入出庫の直後ごとに0〜10個に収まるか調べます。返り値は0始まりの位置で、範囲外がなければ −1 です。元の版は訂正後も読めます。
<p><small>図は3件をブラウザー内で計算しています。.NET の実行には同梱のローカル NuGet を使います。</small></p></article></section>
<article><h2>索引を作る時間を取り戻せるか</h2>
下の比較は別の合成データによる .NET の実測からの試算です。訂正ごとに、範囲外となる最初の位置を1回探します。
<div class="controls">
<label>件数<select id="size"><option value="16">16 件</option><option value="4096">4,096 件</option><option value="1000000" selected>100 万件</option></select></label>
<label>最初の違反<select id="scenario"><option value="late">後半</option><option value="first">先頭</option><option value="none">違反なし</option></select></label>
<label>訂正回数<input type="number" id="edits" min="1" max="1000000" value="10"></label>
<label>通常版の準備<select id="copy"><option value="0">既存配列を使用</option><option value="1">配列を複製</option></select></label>
</div>
<div id="estimate" class="status" aria-live="polite"></div><div id="bars"></div>
<div style="overflow:auto"><table><thead><tr><th>方式</th><th>初期構築</th><th>訂正と検索 / 回</th><th>割り当て / 回</th><th>1版の保持</th></tr></thead><tbody id="values"></tbody></table></div>
<p><small>通常版と手書き版はその場で書き換えます。試作は訂正した位置から根までを作り直し、元の版と残りを共有します。先頭で違反が分かると通常版は1件で止まれるので、索引が不利です。保持は管理ヒープの差で、旧版を何個も残すと増えます。</small></p>
<details><summary>5組それぞれの試算と前提</summary><div id="trials" style="overflow:auto"></div>
<p>各組について、初期構築の平均時間に訂正・検索の平均時間と回数の積を足しました。棒の長さは5組の合計時間の中央値を最長の方式と比較したものです。表は各費用の中央値なので、合計とは一致しない場合があります。保持は同じ件数の全15組の中央値です。既存配列を使う設定でも、通常版の配列は保持量に含みます。</p>
<p>同じ平均費用が続くと仮定しています。長期の GC、追加入力、削除、表示は含みません。Linux x64、.NET 10.0.16、段階コンパイル無効。実アプリの予測には利用先のデータで再計測してください。</p></details></article>
<p><a href="https://github.com/Immutive/Immutive/blob/b24451ed9a78403365fe7386be5df3423e405460938efaa0bcce6355a0b8d9a9/docs/experiments/prefix-index/results.ja.md">実験条件と全試行を見る</a></p>
<script>
const data=__RESULTS__, el=id=>document.getElementById(id);
const names=['通常の走査','PrefixSums 試作','手書き可変索引'];
const f=x=>x.toLocaleString('ja-JP',{maximumFractionDigits:2}), med=a=>a.slice().sort((a,b)=>a-b)[2];
function time(x){return x>=1e9?f(x/1e9)+' s':x>=1e6?f(x/1e6)+' ms':x>=1e3?f(x/1e3)+' µs':f(x)+' ns'}
function stock(){
 const n=+el('out').value,v=[8,8-n,13-n],first=v.findIndex(x=>x<0||x>10);
 el('qty').textContent=n+' 個';
 const y=x=>120-9*x;
 el('graph').innerHTML=[10,0].map(x=>'<path d="M28 '+y(x)+'h298" stroke="#809e9d" stroke-dasharray="4 4"/><text x="4" y="'+(y(x)+5)+'" font-size="13">'+x+'</text>').join('')+
 '<path fill="none" stroke="#265d8d" stroke-width="3" d="M30 120'+v.map((a,i)=>' L'+(83+104*i)+' '+y(a)).join('')+'"/>'+
 v.map((x,i)=>'<g transform="translate('+(83+104*i)+' 0)" text-anchor="middle"><circle r="6" cy="'+y(x)+'" fill="'+(x<0||x>10?'#b34a28':'#136957')+'"/><text y="'+(x>10?y(x)+23:y(x)-10)+'">'+x+'</text><text y="179" font-size="13">'+(i===1?'出庫 '+n:'入庫 '+[8,0,5][i])+'</text></g>').join('');
 el('message').innerHTML='最終在庫 '+v[2]+' 個。<b class="'+(first>=0?'bad':'')+'">'+(first<0?'全件が範囲内です。':(first+1)+' 件目で'+(v[first]<0?'在庫不足です。':'上限を超えます。'))+'</b>';
 el('code').textContent='using Immutive.PrefixSums;\n\nvar stock = PrefixSumIndex.Create(\n    [8, -9, 5]);\nvar next = stock.SetItem(1, -'+n+');\n\nnext.IndexOfFirstOutside(0, 10); // '+first+'\n// next.Total = '+v[2]+'\n// stock.Total = 4';
}
function compare(){
 const n=+el('edits').value;
 if(!el('edits').checkValidity()||n<1){el('estimate').textContent='1〜1,000,000 の整数を指定してください。';for(let id of ['bars','values','trials'])el(id).innerHTML='';return}
 const series=data[el('size').value+el('scenario').value];
 const setup=series.map((m,i)=>m.build.map(x=>i||+el('copy').value?x:0));
 const total=series.map((m,i)=>m.time.map((x,t)=>setup[i][t]+x*n)),times=total.map(med);
 const wins=total[1].filter((x,i)=>x<total[0][i]).length;
 const thresholds=series[0].time.map((x,t)=>{let d=x-series[1].time[t];return d>0?Math.max(1,Math.ceil((setup[1][t]-setup[0][t])/d)):Infinity}).filter(Number.isFinite);
 el('estimate').innerHTML='<b class="'+(wins<3?'bad':'')+'">試作が通常の走査より短いのは5組中 '+wins+' 組。</b> '+(thresholds.length?'訂正1回の費用が下がる '+thresholds.length+' 組では、初期費用を回収する目安は '+Math.min(...thresholds)+'〜'+Math.max(...thresholds)+' 回です。':'全組で試作の訂正と検索が高く、回数を増やしても初期費用を回収できません。');
 el('bars').innerHTML=times.map((x,i)=>'<div class="head"><span>'+names[i]+'</span><strong>'+time(x)+'</strong></div><i style="background:'+['#6f8795','#136957','#5277a1'][i]+';width:'+100*x/Math.max(...times)+'%"></i>').join('');
 el('values').innerHTML=series.map((m,i)=>'<tr class="'+(i===1?'active':'')+'"><td>'+names[i]+'</td><td>'+time(med(setup[i]))+'</td><td>'+time(med(m.time))+'</td><td>'+f(m.alloc)+' B</td><td>'+f(m.retained)+' B</td></tr>').join('');
 el('trials').innerHTML='<table><tr><th>方式</th>'+[1,2,3,4,5].map(i=>'<th>'+i+' 組</th>').join('')+'</tr>'+total.map((r,i)=>'<tr><td>'+names[i]+'</td>'+r.map(x=>'<td>'+time(x)+'</td>').join('')+'</tr>').join('')+'</table>';
}
el('fix').onclick=()=>{el('out').value=3;stock()};
el('out').oninput=stock;
for(const id of ['size','scenario','edits','copy'])el(id).oninput=compare;
stock();compare();
</script></html>"""
Path('PrefixSums.html').write_text(html.replace('__RESULTS__', json.dumps(data, separators=(',',':'))))
