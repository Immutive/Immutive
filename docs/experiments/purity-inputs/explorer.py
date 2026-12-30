"""Build a local Japanese review of the paired #421 method census."""
import argparse
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[3]))
from design import brand
from compare import load

parser = argparse.ArgumentParser(description=__doc__)
for name in ("before", "after", "output"):
    parser.add_argument(name, type=Path)
args = parser.parse_args()
old, first = load(args.before)
new, last = load(args.after)
if old["SourceTextSha256"] != new["SourceTextSha256"] or first.keys() != last.keys():
    raise ValueError("Different census inputs")
data = []
for key, r in last.items():
    a = first[key]
    data.append([r["Project"].removeprefix("Immutive."), r["File"], r["Line"], r["Method"], a["Diagnostic"],
                 r["Diagnostic"], a["SignatureDetail"] or a["Reason"], r["SignatureDetail"] or r["Reason"], r["Message"], a["Message"]])
if (old["Unknown"], new["Unknown"], len(data)) != (1950, 1942, 1966):
    raise ValueError("Expected the #421 inputs")
doc = r'''<!doctype html>
<html lang="ja">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Purity beta.5 ｜ 4製品のメソッド別診断</title>
<style>
__BRAND__
body{background:var(--soft);font:15px/1.65 var(--sans);color:var(--ink);margin:0}
main{margin:auto;max-width:1110px;padding:30px 20px}
h1{font-size:clamp(23px,3vw,33px);letter-spacing:-.03em;margin:6px 0}
p{margin:5px 0 14px;color:var(--body)}
small{font-weight:600;color:var(--blue);font-size:14px}
nav,form,footer,article{display:grid;gap:10px}
nav{grid-template-columns:repeat(4,1fr);margin:22px 0}
button,select,input{border:1px solid var(--control-line);border-radius:var(--radius);padding:9px 12px;background:var(--paper);font:inherit;min-width:0;color:inherit;cursor:pointer}
input{cursor:text}
button:hover{background:var(--hover)}
button:disabled{cursor:default;color:var(--muted);opacity:.6}
button:focus-visible,select:focus-visible,input:focus-visible,a:focus-visible{outline:3px solid var(--focus);outline-offset:2px}
nav button{text-align:left;border:var(--border);padding:12px 16px}
nav b{display:block;font-size:25px;line-height:1.35}
nav button[aria-pressed=true]{color:white;background:var(--pressed);border-color:var(--pressed)}
form{grid-template-columns:1.6fr 1fr 1.25fr auto;align-items:end}
label{display:grid;gap:3px;font-weight:550;min-width:0;font-size:14px}
form button{font-size:14px}
#status{margin:22px 0 7px;font-weight:600;font-size:14px}
#list{background:var(--paper);border:var(--border);border-radius:var(--radius-lg);overflow:hidden}
article{grid-template-columns:145px minmax(0,1fr) 205px;align-items:start;padding:14px 16px;overflow-wrap:anywhere}
article+article{border-top:var(--border)}
article:hover{background:var(--hover)}
article b{font-size:14px}
a{color:var(--pressed);font-weight:550;text-decoration:underline;text-underline-offset:3px;font-size:13px}
code{font:13px/1.6 var(--mono);color:var(--ink);background:none;padding:0;white-space:normal}
article div>span{display:block;font-size:13px;color:var(--muted)}
mark{display:inline-block;background:var(--warning-bg);color:var(--warning);padding:3px 9px;font-weight:600;border-radius:4px;font-size:13px}
mark.ok{color:var(--success);background:var(--success-bg)}
footer{grid-template-columns:auto 1fr auto;text-align:center;align-items:center;margin-block:14px}
#list>p{margin:20px}
aside{padding-top:16px;border-top:var(--border);font-size:13px;color:var(--muted)}
@media(max-width:850px){article{grid-template-columns:1fr;gap:5px}nav,form{grid-template-columns:1fr 1fr}main{padding:18px 12px}nav button{padding:10px;font-size:14px}}
@media(max-width:530px){form{grid-template-columns:1fr}nav button{display:block;text-align:center}nav b{font-size:22px}}
</style>
<main>
<small>Immutive.Purity　 /　1.0.0-beta.5</small>
<h1>4製品のメソッド別診断</h1>
<p>beta.4 で未確認だった1,950件のうち、8件で副作用がないことを検証できました。うち3件には例外の可能性があります。別の14件では検査が止まる理由や位置が変わりました。</p>
<nav aria-label="表示する範囲">
<button type="button" aria-pressed="true">新たに検証済み<b>8</b></button>
<button type="button" aria-pressed="false">未確認のまま診断が変化<b>14</b></button>
<button type="button" aria-pressed="false">beta.5 の未確認<b>1,942</b></button>
<button type="button" aria-pressed="false">通常メソッド全体<b>1,966</b></button>
</nav>
<form>
<label>メソッド・ファイル・診断文<input id="q" type="search" placeholder="例　NamespacePrefix"></label>
<label>製品<select id="project"><option value="">すべての製品</option></select></label>
<label>beta.5 の主な理由<select id="reason"></select></label>
<button type="reset">条件をクリア</button>
</form>
<div id="status" aria-live="polite"></div>
<div id="list"></div>
<footer><button id="prev">前の25件</button><span id="page"></span><button id="next">次の25件</button></footer>
<aside>左から beta.4 → beta.5 の診断です。詳細には両版の診断を表示します。ファイル名から GitHub の対象行を開けます。検索・集計にはネットワーク接続が不要です。<br>
PURE002 は例外の可能性を示し、PURE003 は未確認を示します。分類は beta.5 の主な理由に基づきます。意図的な副作用や未対応の署名も母集団に含みます。プロジェクトごとに共有ソースを数え、業務例を含む選定17件と別に集計しています。</aside>
</main>
<script>
const rows=__ROWS__, $=s=>document.querySelector(s), scopes=[r=>r[4]==='PURE003'&&['clean','PURE002'].includes(r[5]),r=>r[4]==='PURE003'&&r[5]==='PURE003'&&r[8]!==r[9],r=>r[5]==='PURE003',()=>true];
const dict={'unsupported signature or dispatch':'署名・呼び出し方法','unsupported Invocation':'メソッド呼び出し','unsupported IsPattern':'パターン照合','no source constructor in this compilation':'コンストラクターの実装','unsupported Binary':'二項演算','type initialization may have effects':'型初期化','external implementation unavailable in this compilation':'外部実装','parameter':'入力引数','by-reference parameter':'参照渡し引数','generic method constraints or shape':'ジェネリック制約・形式','receiver is not a verified read-only input':'呼び出し対象','virtual or abstract member':'仮想・抽象メンバー','result is not a verified value':'戻り値','unsupported Throw':'例外を投げる処理','unsupported VariableDeclarator':'変数宣言','clean':'診断なし','PURE002':'例外の可能性'};
let mode=0,offset=0;
const reason=r=>r[7]||r[5], label=x=>dict[x]||x;
const add=(parent,name,value)=>{const e=document.createElement(name);if(value!==undefined)e.textContent=value;parent.append(e);return e};
const options=(select,items)=>items.forEach(([key,name])=>select.add(new Option(name,key)));
options($('#project'),[...new Set(rows.map(r=>r[0]))].sort().map(x=>[x,x]));
const name=x=>x==='clean'?'診断なし':x;
function render(){
 const search=$('#q').value.toLowerCase().trim(), project=$('#project').value, why=$('#reason').value;
 const result=rows.filter(r=>scopes[mode](r)&&(!project||r[0]===project)&&(!why||why===reason(r))&&(!search||r.join(' ').toLowerCase().includes(search)));
 const list=$('#list');list.replaceChildren();
 $('#status').textContent=result.length.toLocaleString('ja-JP')+' 件　beta.5 の理由で分類';
 if(!result.length)add(list,'p','該当するメソッドがありません。表示範囲や絞り込み条件を変更してください。');
 for(const r of result.slice(offset,offset+25)){
   const line=add(list,'article'), first=add(line,'div'), mid=add(line,'div'), last=add(line,'div');
   add(first,'b',r[0]);add(first,'span',name(r[4])+' → '+name(r[5]));
   add(mid,'code',r[3]);add(mid,'span','beta.5　'+(r[8]||'診断なし'));
   if(r[8]!==r[9])add(mid,'span','beta.4　'+(r[9]||'診断なし'));
   const mark=add(last,'mark',label(reason(r)));
   if(reason(r)==='clean'||reason(r)==='PURE002')mark.className='ok';
   const link=add(add(last,'div'),'a',r[1].split('/').pop()+'　'+r[2]+'行');
   link.href='https://github.com/Immutive/Immutive/blob/903f3e5529286c4ccb6ac16f1e0ba128e994d1a3cadff8f13ea1599cec6f1d14/'+r[1].split('/').map(encodeURIComponent).join('/')+'#L'+r[2];
   link.rel='noreferrer';link.target='_blank';
 }
 $('#prev').disabled=offset===0;$('#next').disabled=offset+25>=result.length;
 $('#page').textContent=result.length?(offset+1)+'–'+Math.min(offset+25,result.length)+' 件目':'0 件';
}
function select(i){
 mode=i;offset=0;
 document.querySelectorAll('nav button').forEach((b,n)=>b.setAttribute('aria-pressed',i===n?'true':'false'));
 const stats=new Map();for(const r of rows.filter(scopes[i]))stats.set(reason(r),(stats.get(reason(r))||0)+1);
 $('#reason').replaceChildren(new Option('すべての理由',''));
 options($('#reason'),[...stats].sort((a,b)=>b[1]-a[1]).map(([k,n])=>[k,label(k)+'（'+n+'）']));
 render();
}
document.querySelectorAll('nav button').forEach((b,n)=>b.onclick=()=>select(n));
$('form').oninput=()=>{offset=0;render()};
$('form').onsubmit=e=>e.preventDefault();
$('form').onreset=e=>{e.preventDefault();$('#project').value='';$('#q').value='';select(mode)};
for(const [id,n] of [['#prev',-25],['#next',25]])$(id).onclick=()=>{offset+=n;render();$('#status').scrollIntoView()};
select(0);
</script>
</html>
'''
args.output.write_text(doc.replace('__BRAND__', brand.stylesheet()).replace(
    '__ROWS__', json.dumps(data, ensure_ascii=False, separators=(',', ':')).replace('<', r'\u003c')), encoding='utf-8')
