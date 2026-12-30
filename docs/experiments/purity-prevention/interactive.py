"""Create an offline comparison report from the committed measurements."""
import csv
import html
import json
from pathlib import Path
from statistics import median
import sys

root = Path(__file__).resolve().parent

def read(name):
    return json.loads((root / name).read_bytes())

def escape(value):
    return html.escape(str(value))

def ratio(n, d):
    return f"{n}/{d}（{100*n/d:.1f}%）"

def rate(value):
    return f"{(value - 1)*100:+.2f}%"

q = read("quality.json")
o, n = read("oracle/results.json")["results"]
i = read("injections.json")
s = read("late/summary.json")
p = read("performance.json")
assert n["package_sha256"] == q["package_sha256"] and o["package_sha256"] == q["baseline"]["package_sha256"]
assert i["candidate"].endswith(q["commit"]) and i["baseline"].endswith(q["baseline"]["commit"])
prior, now = o["summary"], n["summary"]
before, after = [i[k]["previously_unknown"] for k in ("before", "after")]
data = []
snippets = {}
for line in (root / "oracle/cases.txt").read_text().splitlines():
    if line.strip() and not line.startswith("#"):
        name, _, reason, code = line.split(maxsplit=3)
        snippets[name] = code
tags = {"effect":"副作用", "critical":"重大な副作用", "pure":"純粋", "opaque":"未確認", "throws":"例外"}
for a,b in zip(o["rows"], n["rows"], strict=True):
    assert a["name"] == b["name"]
    def result(row):
        return row["observed"] + (" ✓" if row["passed"] else " ×")
    data.append([tags[b["expected"]], b["name"], result(a), result(b), snippets[b["name"]],
                 b.get("message") or "診断なし", a.get("message") or "診断なし"])
methods = []
with (root / 'methods.csv').open(encoding="utf-8-sig") as file:
    for row in csv.DictReader(file):
        methods.append([row["Project"], row["Method"], row["rc.2"], row["rc.3"],
            row["File"]+" • "+row["Line"], row["Message"] or "診断なし", row["Blockers"]])
late = []
singles = read("late/isolated.json")
extra = read("extra/injections.json")
def identifier(r):
    return tuple(r[k] for k in ("Project","File","Line","Column","Method","Probe"))
with (root / "late/isolated.csv").open(encoding="utf-8-sig") as file:
    replay = {identifier(row): row["rc.3-alone"] for row in csv.DictReader(file)}
with (root / "late/details.csv").open(encoding="utf-8-sig") as file:
    for row in csv.DictReader(file):
        late.append([row["Probe"], row["Method"], row["Former"], row["Current"],
            row["File"]+" • "+row["Line"], row["OtherFinding"] or "", "注入前の rc.3　"+row["rc.3"]+"　　単独での再検査　"+replay.get(identifier(row),"対象外")])
assert len(late)==s["all"]["after"]["total"] and len(methods)==read("census-summary.json")["total"]
metrics = []
for wk in p["workloads"]:
    samples = wk["samples"]
    def change(arm, denominator):
        return median(r[arm]["elapsed_ns"]/r[denominator]["elapsed_ns"] for r in samples)
    old, new = [change(k,"control") for k in ("baseline","package")]
    exceed = sum(r["package"]["elapsed_ns"]>1.1*r["control"]["elapsed_ns"] for r in samples)
    metrics.append([str(wk["callers"])+"か所" if wk["callers"] else "受注アプリ",
                    old, new, change("package","baseline"), exceed])
goals = [
    ("既知の副作用", "99%以上", "known_id", "known"),
    ("位置と理由が一致", "95%以上", "known_strict", "known"),
]
scores = [[title, threshold, *[ratio(m[key],m[total]) for m in (prior, now)]] for title,threshold,key,total in goals]
scores += [["重大な見逃し","0件",*[str(len(m["critical_misses"]))+"件" for m in (prior,now)]],
           ["純粋な対照への誤報","1%未満",*[ratio(len(m["false_positives"]),m["pure"]) for m in (prior,now)]],
           ["未確認への冒頭注入","95%以上",*[ratio(m["exact"],m["trials"]) for m in (before,after)]],
           ["再ビルドの最大増加率","各中央値 +10%以内",*[rate(max(m[a] for m in metrics)) for a in (1,2)]]]
def table(titles, rows):
    return '<div class="scroll"><table><thead><tr>' + ''.join('<th>'+escape(t)+'</th>' for t in titles) + '</tr></thead><tbody>' + ''.join('<tr>'+''.join('<td>'+escape(cell)+'</td>' for cell in row)+'</tr>' for row in rows)+'</tbody></table></div>'

def latescore(group):
    r=s[group]["after"]
    matches=r["counts"].get("exact",0)
    other=r["counts"].get("different",0)
    return [ratio(matches,r["total"]),other,r["total"]-matches-other]
late_table = [[title,*latescore(k)] for k,title in (("all","全対象"),("previously_unknown","rc.2 で未確認"),
            ("prior_effect","rc.3 で既に副作用あり"),("no_prior_effect","rc.3 で副作用の診断なし")) if s[k]["after"]["total"]]
gate = all(now["thresholds"].values()) and now["known_strict"]*100>=95*now["known"] and i["unknown_at_least_95pct"] and q["targets"]["build_10"]
view = json.dumps([data,methods,late], ensure_ascii=False, separators=(",",":")).replace("<","\\u003c")
head = """<!doctype html><html lang="ja"><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1"><title>Purity rc.3 検証ノート</title>
<style>
*{box-sizing:border-box}body{background:#f5f6f2;color:#192e35;margin:0;font:16px/1.85 system-ui,sans-serif}
header{background:#103943;color:#fff;padding:36px 0 64px}main,header div{width:min(1060px,93%);margin:auto}
header small{color:#86ebca;font-weight:bold;letter-spacing:.12em}h1{font-size:clamp(26px,4vw,43px);margin:12px 0;line-height:1.4}
main{margin-top:-32px;margin-bottom:90px}section,details{background:white;border:1px solid #dfe5df;border-radius:12px;padding:clamp(12px,3vw,34px);margin:0 0 20px}
h2{font-size:21px;margin:0 0 10px}h3{font-size:16px;margin:24px 0 6px}p{margin:10px 0}small,footer{font-size:14px;color:#425c65;overflow-wrap:anywhere}
.scroll{overflow:auto;margin:10px 0}table{border-collapse:collapse;width:100%;font-size:15px;font-variant-numeric:tabular-nums;white-space:nowrap}
td,th{padding:9px 13px;text-align:right;border-bottom:1px solid #dee7e5}th:first-child,td:first-child{text-align:left}th{background:#edf3f0;font-weight:600}
td:last-child{font-weight:700}tr:hover{background:#eef8f6}.note{border-left:4px solid #cd7d23;padding:10px 18px;background:#fff8eb}
code,pre{font-family:ui-monospace,monospace;white-space:pre-wrap;overflow-wrap:anywhere;font-size:14px}
button,input,select{font:inherit;padding:6px 10px;border:1px solid #7b908d;border-radius:6px;background:white;color:inherit;max-width:100%}
button,select,summary{cursor:pointer}button:disabled{cursor:default;opacity:.5}button[aria-pressed=true]{color:white;background:#096753}
.flex{display:flex;gap:10px;align-items:center;flex-wrap:wrap;margin:12px 0}.flex input{flex:auto}
#rows details{border-radius:6px;padding:12px;margin:7px 0}summary{overflow-wrap:anywhere}
summary span{font-size:14px;font-weight:bold;color:#086553;display:block}#rows p{font-size:14px;overflow-wrap:anywhere}details[open]{background:#f6faf8}
</style>"""
body = f"""
<header><div><small>IMMUTIVE　/　PURITY　1.0.0-rc.3</small><h1>未確認のコードに入った副作用を見つける</h1>
固定試験の目標は{'すべて達成' if gate else '一部未達'}。検証用の候補で、公開版ではありません。</div></header>
<main><section><h2>01　ポカミス防止の判定</h2><p>v1.0.0 の準備に進めると判断しました。大規模な再解析の負荷が増えたため、安定版の公開は改善後を勧めます。</p>
{table(['項目','目標','rc.2','rc.3'],scores)}
<p>副作用の検出は PURE001。重大な例は外部への書き込み、共有状態の変更、明示的な非純粋境界の計 {now['critical']} 件です。位置と理由は指定の操作または呼び出しと主診断の範囲、理由を照合しました。</p>
<p class="note">誤報は純粋な対照で PURE001 が出た件数です。{now["pure_diagnostics"].get("PURE003",0)} 件は依然 PURE003 で未確認です。46 件は目的に合わせて選んだ例で、利用者全体での誤報率を保証しません。</p>
</section><section><h2>02　実コードを変えたらどうなるか</h2>
<p>rc.2 当時の4製品の通常メソッド {i['before']['all']['methods']:,} 件を固定し、各種類を製品単位で一斉に注入しました。変えたコードはメモリ上でコンパイルし、実行していません。別の箇所に警告が出ても、注入した式そのものへのエラーだけを成功と数えます。</p>
<h3>冒頭に注入　／　rc.2 で未確認だった {before['methods']:,} 件</h3>
{table(['操作','rc.2','rc.3'],[[title,*[ratio(m["by_kind"][k],m["methods"]) for m in (before,after)]] for k,title in [('clock','時計'),('guid','GUID 生成'),('write','共有フィールド更新'),('output','コンソール出力'),('helper','共有状態を読むヘルパー')]])}
<h3>追加試験　／　複数文のあるメソッドの最後の return 直前</h3>
{table(['集合','注入位置に一致','別の箇所で PURE001','PURE001 なし'],late_table)}
<small>最後の return に到達可能なメソッドに時計と出力を別々に追加。行の母集団には重複があります。複数の副作用がある場合、主診断が先に見つかった別の箇所を示すことがあります。同時に変えた呼び出し先の影響も含み得ます。</small>
<p class="note">同時注入で位置が外れた {s['all']['after']['counts']['different']} 件を単独で再検査。元のコードで PURE001 がなかった {singles['no_prior_effect']['exact']} 件はすべて位置まで一致し、残る {singles['prior_effect']['different']} 件は編集前と同じ副作用が主診断になりました。複数箇所を同時に直すときは、修正後の再検査が必要です。</p>
<h3>もともとあるコードの警告</h3>
<p>rc.2 で未確認だった {before['methods']:,} 件のうち91件で新たに PURE001 が出ました。書き込みが85件、現在のカルチャへの依存が6件です。意図したビルダーの操作やハッシュ値の保存も含みます。自動確認が増えたと数えていません。</p>
<p>追加した Optimize と StateMachines の通常メソッド {extra['after']['all']['methods']} 件では、冒頭注入は全体で {ratio(extra['after']['all']['exact'],extra['after']['all']['trials'])}。4製品の判定とは別に集計しました。</p></section>
<section><h2>03　再ビルドでどれだけ待つか</h2>
{table(['対象','rc.2 対未導入','rc.3 対未導入','rc.3 対 rc.2','未導入比 +10%超'],[[a,rate(b),rate(c),rate(d),str(e)+'/6'] for a,b,c,d,e in metrics])}
<p>各条件の実行順を全6通りに変え、同じ組で経過時間を割って中央値を算出しました。個別例では編集後の文書診断が128か所で17.22→18.56 ms、受注アプリで8.22→10.08 ms に延びました。初回や編集時の測定は検証資料の builds.ja.md と editing.ja.md にまとめました。個別のビルドでは表の中央値を超える場合があります。</p>
<p class="note"><strong>大規模導入では再解析が重くなりました。</strong> PureByDefault で4製品を毎回まとめて解析し直した追加試験では、経過時間の中央値が10.69→15.28秒。組ごとの比の中央値で経過時間 +42.9%、CPU 時間 +49.2%、割り当て +38.8% でした。通常の1回の編集やビルドとは測定範囲が異なります。</p></section>
<section><h2>04　1件ずつ確認する</h2>
<div id="tabs" class="flex"><button type="button">独立例</button><button type="button">変更前の実コード</button><button type="button">末尾の注入</button></div>
<p id="intro"></p>
<div class="flex"><select id="category" aria-label="分類"></select><select id="outcome" aria-label="rc.3 の結果"></select>
<input type="search" id="find" aria-label="検索" placeholder="メソッド名、診断、ファイル名で検索">
<label><input type="checkbox" id="changes"> 結果の変化のみ</label></div>
<div class="flex"><button id="prev">前へ</button><button id="next">次へ</button><span id="count" aria-live="polite"></span></div>
<div id="rows"></div></section>
<section><h2>05　既存プロジェクトで試す</h2>
<p>計算に [Pure] を付けるか PureByDefault の対象にします。未確認も拒否したい場合は PURE003 をエラーにします。下記は副作用と不正な仮定を優先する .editorconfig の例です。既定の重大度は変更していません。</p>
<pre>[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = suggestion
dotnet_diagnostic.PURE003.severity = suggestion
dotnet_diagnostic.PURE004.severity = error
dotnet_diagnostic.PURE005.severity = suggestion</pre>
<p>未確認を抑制してきた利用者は、更新後に PURE001 が出る場合があります。例外の可能性は PURE002 です。外部 DLL、実行時に決まる呼び出しや複雑な別名、解析上限などがあるため、診断のないことだけで任意の計算の純粋性を保証できません。</p>
<p>従来の業務例の検証は {q['field']['verified']}/{q['field']['total']} 件です。自動確認の参考値として、副作用検出の分母からは外しています。</p></section>
<footer>rc.3 の SHA-256　{q['package_sha256']}<br>ソース　{q['commit']}</footer></main>
<script type="application/json" id="data">{view}</script>
"""
script = """
<script>
const byId=id=>document.getElementById(id);
const sets=JSON.parse(byId("data").textContent);
const messages=[
"✓ は各分類の期待を満たした例です。純粋な例では誤報がなければ ✓ とし、未確認を区別しています。例を開くと検査対象と新旧の理由が表示されます。",
"rc.3 ソースの4製品を両版で比較しました。冒頭の注入試験とは入力の時点が異なります。clean は主診断なし、PURE003 は未確認です。",
"exact は注入した式、different は別の位置への PURE001 です。late-clock は時計、late-output は出力です。"
];
let mode=0, start=0;
function elem(tag,value){
 const el=document.createElement(tag);el.textContent=value;return el;
}
function draw(){
 const term=byId("find").value.trim().toLowerCase(), c=byId("category").value, o=byId("outcome").value;
 const list=sets[mode].filter(r=>(!c||r[0]===c)&&(!o||r[3]===o)&&(!byId("changes").checked||r[2]!==r[3])&&(!term||r.join(" ").toLowerCase().includes(term)));
 const box=byId("rows");box.replaceChildren();
 byId("count").textContent=list.length?(start+1)+"–"+Math.min(list.length,start+12)+" / "+list.length+" 件":"該当なし";
 byId("prev").disabled=start===0;byId("next").disabled=start+12>=list.length;
 for(const r of list.slice(start,start+12)){
    const item=document.createElement("details"), top=elem("summary",r[1]);
    top.append(elem("span",r[0]+"　　"+r[2]+" → "+r[3]));
    item.append(top,elem("pre",r[4]),elem("p","rc.3　"+(r[5]||r[3])));
    if(r[6])item.append(elem("p",(mode===0?"rc.2　":mode===1?"制約　":"")+r[6]));
    box.append(item);
 }
}
const tabs=Array.from(byId("tabs").children);
function show(idx){
 mode=idx;start=0;byId("intro").textContent=messages[mode];
 tabs.forEach((t,n)=>t.setAttribute("aria-pressed",n===idx?"true":"false"));
 byId("find").value="";byId("changes").checked=false;
 for(const [field,col,label] of [["category",0,"全分類"],["outcome",3,"rc.3 の全結果"]]){
   const choices=byId(field);choices.replaceChildren(new Option(label,""));
   for(const v of Array.from(new Set(sets[mode].map(r=>r[col]))).sort())choices.append(new Option(v,v));
 }
 draw();
}
tabs.forEach((x,n)=>x.onclick=()=>show(n));
for(const id of ["find","category","outcome","changes"])byId(id).oninput=()=>{start=0;draw()};
byId("next").onclick=()=>{start+=12;draw()};byId("prev").onclick=()=>{start-=12;draw()};
show(0);
</script></html>
"""
Path(sys.argv[1]).write_text(head+body+script,encoding="utf-8")
