"""Build a single-file, offline Purity comparison from one verified package run."""
import html
import json
import math
import re
import sys
from collections import Counter
from itertools import permutations
from pathlib import Path
from statistics import median

if len(sys.argv) != 3:
    raise SystemExit("interactive.py VERIFIED_DIRECTORY OUTPUT_HTML")
root, dest = map(Path, sys.argv[1:])
def read(name):
    return json.loads((root / (name + '.json')).read_bytes())

def require(ok, message):
    if not ok:
        raise ValueError(message)

def esc(v):
    return html.escape(str(v), quote=True)

def num(n):
    return f'{n:,}'

def pct(x):
    return f'{100*(x-1):+.2f}%'.replace('-', '−')

def display_id(x):
    return '診断なし' if x == 'clean' else x

def badge(ok):
    return '<span class="status ' + ('ok">達成' if ok else 'bad">未達') + '</span>'

def table(headers, rows, caption, css=''):
    heads = ''.join(f'<th scope="col">{esc(h)}</th>' for h in headers)
    body = ''.join('<tr>'+''.join(f'<td>{esc(cell)}</td>' for cell in row)+'</tr>' for row in rows)
    return (f'<div class="scroll {css}" tabindex="0" role="region" aria-label="{esc(caption)}">'
            f'<table><thead><tr>{heads}</tr></thead><tbody>{body}</tbody></table></div>')

quality, perf, b, c = map(read, ['quality','performance','baseline-census','census'])
base = quality['baseline']
old, new = [x['version'].split('-', 1)[-1] for x in (base,quality)]
ids = ['clean','PURE002','PURE001','PURE003']
for block, arm, dataset in ((base,'baseline',b),(quality,'package',c)):
    require(all(block[k] == perf['versions'][arm][k] for k in ('version','commit','package_sha256')), 'Different package metadata')
    require(dataset['Analyzer'] == block['version']+'+'+block['commit'], 'Census does not match package')
    require(all(re.fullmatch('[0-9a-f]{40,64}',block[k]) for k in ('commit','package_sha256')), 'Bad commit or digest')
require(all(b[k] == c[k] for k in ('SourceTextSha256','Total','Roslyn','Runtime')), 'Different sources or host')

def index(report):
    key = ('Project','File','Line','Column','Method','Result')
    data = {tuple(m[f] for f in key):m for m in report['Methods']}
    require(len(data) == len(report['Methods']) == report['Total'], 'Duplicate declarations')
    require(all(m['Diagnostic'] in ids for m in data.values()),'Unexpected diagnostic')
    require(sum(m['Diagnostic']=='PURE003' for m in data.values()) == report['Unknown'], 'Unknown count drift')
    return data
before, after = index(b), index(c)
require(before.keys()==after.keys() and all(before[k]['Features']==after[k]['Features'] for k in before), 'Changed population')

def codes(m):
    return {s.partition(':')[0] for s in m['Blockers'] or []}
def is_trio(m):
    return codes(m)=={'receiver','parameter','result'}
def verified(id):
    return id in ('clean','PURE002')

baseline_codes = any(m['Blockers'] is not None for m in before.values())
groups = {'all':list(before),
          'generic-method':[k for k,m in before.items() if 'generic-method' in m['Features']],
          'trio':[k for k,m in before.items() if is_trio(m)],
          'instance':[k for k,m in before.items() if 'instance' in m['Features']],
          'generic-owner':[k for k,m in before.items() if 'generic-owner' in m['Features']]}
if not baseline_codes:
    # Older comparison packages did not expose blocking conditions.
    groups.pop('trio')
labels={'all':'通常メソッド','generic-method':'メソッドが型引数を取る','trio':'前版で制約が3種類',
        'instance':'インスタンスメソッド','generic-owner':'ジェネリック型のメソッド'}
def outcomes(pop, group):
    return Counter(pop[k]['Diagnostic'] for k in groups[group])
def metric(group, title):
    o, n = outcomes(before,group),outcomes(after,group)
    return (title,num(len(groups[group])),*(f"{num(o[i])} → {num(n[i])}" for i in ids))
totals = [metric(k,labels[k]) for k in groups]
moved = [k for k in before if before[k]['Diagnostic'] != after[k]['Diagnostic']]
gains = [k for k in moved if not verified(before[k]['Diagnostic']) and verified(after[k]['Diagnostic'])]
losses = [k for k in moved if verified(before[k]['Diagnostic']) and not verified(after[k]['Diagnostic'])]
n_clean = sum(after[k]['Diagnostic']=='clean' for k in gains)
trio_text = ''
if 'trio' in groups:
    overlap = len(set(groups['generic-method']) & set(groups['trio']))
    remain = outcomes(after,'trio')['PURE003']
    trio_text = (f"前版で宣言上の制約が引数・インスタンス・戻り値の3種類だけだった {num(len(groups['trio']))} 件を固定して比べました。"
                 f"このうち今回は {num(remain)} 件が未確認です。メソッド自体が型引数を取る群との重複は {num(overlap)} 件です。")
unknowns = [m for m in after.values() if m['Diagnostic']=='PURE003']
multi = sum(len(m['Blockers'] or [])>1 for m in unknowns)
require(multi==c['MultipleBlockers'],'Inconsistent multiple blockers')
condition_labels = {'parameter':'引数','receiver':'インスタンス','result':'戻り値','generic':'ジェネリック関数の形',
             'initializer':'型初期化','dispatch':'仮想呼び出し','ref':'参照渡し','ref-result':'参照戻り値',
             'async':'非同期','lock':'同期','extern':'外部実装','limit':'解析上限','truncated':'引数の調査上限'}
block_counts = Counter(s for m in unknowns for s in codes(m))
block_order = sorted(block_counts,key=lambda s:(-block_counts[s],s))
block_rows=[]
for code in block_order:
    found=[m for m in unknowns if code in codes(m)]
    standalone=sum(codes(m)=={code} for m in found)
    block_rows.append([condition_labels.get(code,code),num(len(found)),num(standalone),num(len(found)-standalone),
                       num(sum('generic-method' in m['Features'] for m in found))])
no_details=sum(m['Blockers'] is None for m in unknowns)
no_condition=sum(m['Blockers']==[] for m in unknowns)
trio_button='<button type="button" id="triple">前版の3種類の群で未確認を見る</button>' if 'trio' in groups else ''
def option(value, text):
    return f'<option value="{esc(value)}">{esc(text)}</option>'
block_options = ''.join(option(s,condition_labels.get(s,s)+'　'+num(block_counts[s])) for s in block_order)
features = ''.join(option(k, labels[k]+'　'+num(len(groups[k]))) for k in groups)
projects = ''.join(option(name,name) for name in sorted({m['Project'] for m in after.values()}))
ranked = []
for k in sorted(after):
    l,r = before[k],after[k]
    left,right = l['Diagnostic'],r['Diagnostic']
    tags=list(r['Features'])
    if baseline_codes and is_trio(l): tags.append('trio')
    if len(r['Blockers'] or [])>1: tags.append('multiple')
    reason = left == right == 'PURE003' and (l['Reason'],l['SignatureDetail'])!=(r['Reason'],r['SignatureDetail'])
    ranked.append(dict(project=k[0], file=k[1], line=k[2], col=k[3], name=k[4], result=k[5],
                       prev=left, now=right, detail=r['Message'] or '', prior=l['Message'] or '',
                       blockers=r['Blockers'] or [], flags=tags, reason=reason))
ranked.sort(key=lambda r:(r['prev']==r['now'],r['now']!='PURE003'))
reasons = sum(r['reason'] for r in ranked)
g0,g1 = [outcomes(x,'generic-method')['PURE003'] for x in (before,after)]
group_desc = f"型引数を取るメソッド {num(len(groups['generic-method']))} 件のうち、未確認は {num(g0)} 件から {num(g1)} 件に変わりました。" if g0!=g1 else f"型引数を取るメソッド {num(len(groups['generic-method']))} 件のうち、両版とも {num(g1)} 件が未確認です。"
def pick_comparison():
    f0,f1=base['field'],quality['field']
    require(f0['total']==f1['total'],'Selection drift')
    for s in (f0,f1):
        require(s['verified']==s['clean']+s['risk'] and s['verified']+s['effect']+s['unknown']==s['total'], 'Invalid selection')
    def summary(title,a,z):
        return [title,num(a['total']),*(f"{a[k]} → {z[k]}" for k in ('clean','risk','effect','unknown'))]
    lines=[summary('選定した計算',f0,f1)]
    note=''
    if 'cohorts' in f1:
        for tag,title in [('local','外部への直接呼び出しなし'),('external','外部への直接呼び出しあり')]:
            a,z=f0['cohorts'][tag],f1['cohorts'][tag]
            require(a['total']==z['total'],'Selection boundary drift')
            lines.append(summary(title,a,z))
        s=f1['trust']
        note=('<p>同じコンパイルとコアライブラリの外にあるメソッドへの明示的な直接呼び出しで事前に分類しました。間接的な依存はこの分類からは分かりません。</p>'
              '<p>外部への直接呼び出しは <code>Finding.Identifier</code> が使う Roslyn の <code>SyntaxFacts.GetKeywordKind</code> です。'
              + ('別試験では実装 DLL の本体と型初期化を確認しました。' if s['offline'] else '実装 DLL の個別検査は未確認です。')
              + ('明示した仮定に PURE005、古い宣言に PURE004 と呼び出しの PURE003 が出ました。' if s['valid_pin'] else '仮定とその失効は未確認です。')
              + '仮定による判断と個別試験は自動検証の件数に加えていません。</p>')
    return lines,note
pick_rows, trust_note = pick_comparison()
field=quality['field']
field_rate=field['verified']/field['total']
field_ok=field['verified']*100 >= field['total']*95
require(field_ok==quality['targets']['field_95'],'Field goal mismatch')
def selected(filename):
    d={}
    for line in (root / filename).read_text(encoding='utf-8').splitlines():
        if line.startswith('Transfer '):break
        hit=re.fullmatch(r'  ((?:examples|products)/\S+\.cs) (\S+) (clean|PURE00[123])(?: (.*))?',line)
        if hit:
            file,name,diag,detail=hit.groups()
            d[(file,name)]=(diag,detail or '')
    return d
s0,s1 = selected('baseline.log'),selected('field.log')
require(s0.keys()==s1.keys() and len(s1)==field['total'], 'Missing or changed selected calculations')
for d,stats in ((s0,base['field']),(s1,field)):
    require([sum(a[0]==i for a in d.values()) for i in ids]==[stats[k] for k in ('clean','risk','effect','unknown')], 'Inconsistent selected diagnostics')
picked = [[f.split('/')[1],name,display_id(s0[(f,name)][0]),display_id(diag),txt or '—'] for (f,name),(diag,txt) in s1.items()]

workloads=perf['workloads']
require({w['callers'] for w in workloads}=={8,128,None} and len(workloads)==3,'Expected three build examples')
arms=('control','baseline','package')
timings=[]
extra=[]
round_rows=[]
roslyn=[]
for w in workloads:
    title=(f"{w['callers']} 呼び出し" if w['callers'] else '受注例')
    samples=w['samples']
    require(len(samples)==perf['rounds'] and set(tuple(s['order']) for s in samples)==set(permutations(arms)), 'Missing build order')
    def paired(key,reference):
        vals=[s['package'][key]/s[reference][key] for s in samples]
        ratio=median(vals)
        require(math.isclose(ratio,w['summary'][key]['package_over_'+reference]['median']), 'Ratio mismatch')
        return pct(ratio),pct(min(vals))+' ～ '+pct(max(vals)),ratio
    def secs(ns):
        return f'{ns/1e9:.3f}'
    vs,spread,ratio=paired('elapsed_ns','control')
    require((ratio<=1.10)==w['within_10_percent'],'Wrong build goal')
    vs_old,spread_old,_=paired('elapsed_ns','baseline')
    timings.append([title,*(secs(median(s[a]['elapsed_ns'] for s in samples)) for a in arms),vs_old,vs,'達成' if ratio<=1.10 else '未達'])
    extra.append([title,spread_old,spread,*(paired(k,a)[0] for k in ('cpu_ns','max_rss_kib') for a in ('baseline','control'))])
    round_rows.append([title,'初回','—',*(secs(w['initial_build'][a]['elapsed_ns']) for a in arms),'—','—'])
    for i,s in enumerate(samples,1):
        order=' → '.join(('なし',old,new)[arms.index(a)] for a in s['order'])
        round_rows.append([title,i,order,*(secs(s[a]['elapsed_ns']) for a in arms),
                      *(pct(s['package']['elapsed_ns']/s[a]['elapsed_ns']) for a in ('baseline','control'))])
    for a,label in [('baseline',old),('package',new)]:
        edits=w['roslyn'][a]['edits']
        roslyn.append([title,label,len(edits),*(f"{median(s[k] for s in edits):,.2f}" for k in ('document_ms','subsequent_build_ms')),
                        *(f"{median(s[k] for s in edits)/1024:,.1f}" for k in ('document_allocated_bytes','subsequent_build_allocated_bytes'))])
build_count=sum(w['within_10_percent'] for w in workloads)
build_ok=build_count==len(workloads)
require(build_ok==quality['targets']['build_10'],'Build goal mismatch')
blocked_note='、'.join(t[0]+'（'+t[-2]+'）' for t in timings if t[-1]=='未達')
blocked_note=('未達は '+blocked_note+' です。' if blocked_note else '今回の全例で目標を達成しました。')
heads=['対象','件数','診断なし','例外の可能性','副作用を検出','未確認']
transfer=[]
for k,t in field['transfers'].items():
    a=base['field']['transfers'][k]
    require(a['total']==t['total'],'Transfer drift')
    transfer.append([k,num(t['total']),*(f"{a[m]} → {t[m]}" for m in ('clean','risk','effect','unknown'))])
example=''
if any('ReplayRules' in check['evidence'] for check in quality['checks']):
    example='''<aside><h3>呼び出しごとに変わる条件</h3>
<p>同梱の ReplayRules は保存した値を使うか、現在の値を取り直すかをジェネリック関数で選びます。</p>
<pre>static T Pick&lt;T&gt;(bool recorded, T input, Func&lt;T, T&gt; stored, Func&lt;T, T&gt; live) =&gt;
    recorded ? stored(input) : live(input);

[Pure] public static int Replay(int saved) =&gt;
    Pick(true, saved, value =&gt; value, _ =&gt; Environment.TickCount);</pre>
<p>この呼び出しでは <code>true</code> で使うラムダが決まり、時計の読み取りは実行されません。分岐が不明なら両方の候補を検査します。
引数式自体は呼び出し前に評価されるため、選ばれない側でも引数を作る時点の副作用を検査します。</p>
<p>この例は呼び出し側の検証です。型引数が未定の宣言を調べた次の集計とは個別に評価します。</p></aside>'''
dataset=json.dumps(ranked,ensure_ascii=False,separators=(',',':')).replace('<',r'\u003c')
css="""
*{box-sizing:border-box}html{color-scheme:light;scroll-padding-top:1rem}
body{margin:0;background:#f4f7fa;color:#182f46;font:16px/1.75 system-ui,"Yu Gothic",sans-serif;font-variant-numeric:tabular-nums}
header,footer{background:#102e46;color:#f7fafc}header{border-top:5px solid #28baa1}
main,header>div,footer>div{width:min(1180px,94%);margin:auto}
header>div,footer>div{padding:30px 6px}header span,.sub{font-size:14px;color:#b4e9df;letter-spacing:.04em}
nav{display:flex;gap:1em;flex-wrap:wrap;margin-top:18px}
nav a{color:#fff;text-decoration-thickness:1px;text-underline-offset:5px}
h1,h2,h3,p{margin:.45em 0}h1{line-height:1.35;font-size:clamp(24px,4vw,41px)}h2{font-size:23px}h3{font-size:18px}
section,.card{border:1px solid #dce5ec;padding:clamp(12px,2.5vw,28px);border-radius:12px;background:white;margin:18px 0;min-width:0}
.cards{display:grid;grid-template-columns:repeat(3,1fr);gap:16px;margin-top:20px}.card{margin:0}
.card b{display:block;font-size:clamp(24px,3.2vw,34px);line-height:1.5;font-weight:700}
.card p,.hint,small{font-size:14px;color:#465f71}
.status{font-size:13px;border-radius:4px;padding:3px 8px;white-space:nowrap}.bad,.PURE003{color:#8d4209;background:#fff1de}.ok,.clean{color:#09584b;background:#ddf7ef}
.PURE002{color:#1b5288;background:#e5f1ff}.PURE001{color:#952733;background:#ffe6e6}
.scroll{overflow:auto;border:1px solid #dde5ed;margin:16px 0;border-radius:7px}
table{border-collapse:collapse;font-size:14px;min-width:100%;text-align:right;line-height:1.5}
th,td{white-space:nowrap;padding:11px 12px;border-bottom:1px solid #e5ecf2}
th:first-child,td:first-child,.free table{text-align:left}
.free td{white-space:normal;overflow-wrap:anywhere;min-width:110px;vertical-align:top}.free td:last-child{min-width:300px}
thead{background:#edf3f7}tbody tr:nth-child(even){background:#f8fafc}tbody tr:hover{background:#eef8f6}
aside{border-left:4px solid #21a18c;background:#f0f9f7;padding:12px 18px;margin:20px 0}
details{border-top:1px solid #dce6ec;padding:10px 0;margin-top:12px}summary{color:#0a5d69;font-weight:600;cursor:pointer}
code,pre{font-family:ui-monospace,monospace;overflow-wrap:anywhere}pre{font-size:14px;background:#12364c;color:#fff;padding:15px;border-radius:8px;overflow:auto}
.filters{display:grid;gap:12px;grid-template-columns:repeat(auto-fit,minmax(185px,1fr));margin-top:22px}label{font-size:14px;font-weight:600}
button,input,select{font:inherit;border-radius:6px;border:1px solid #9eb3c2;padding:8px 10px;background:white;color:inherit;min-height:42px}
select,input{display:block;width:100%;margin-top:4px;font-size:15px;font-weight:400}button{cursor:pointer;font-size:14px}
button:disabled{opacity:.55;cursor:default}button:enabled:hover{background:#e7f2f4}button:focus-visible,select:focus-visible,input:focus-visible,a:focus-visible{outline:3px solid #2ca99d}
.pager{display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin:15px 0}.pager strong{margin-right:auto}
#records{max-height:600px}#records thead{position:sticky;top:0}#records td:first-child{min-width:230px;max-width:420px}
#records small{display:block;font-size:12px;margin-top:5px}footer{font-size:13px;overflow-wrap:anywhere}
@media(max-width:760px){.cards{grid-template-columns:1fr;gap:10px}.card b{font-size:24px}body{font-size:15px}h2{font-size:20px}nav{font-size:14px}}
@media print{.scroll,#records{max-height:none;overflow:visible}table{font-size:9px}td,th{white-space:normal;padding:3px}nav,.filters,button{display:none}header,footer,header span{background:white;color:black}tr,.card{break-inside:avoid}}
"""
page=f"""<!doctype html>
<html lang="ja">
<head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>Purity {esc(old)} → {esc(new)} | 実コードとビルドの比較</title><style>{css}</style></head>
<body><header><div><span>Immutive / Purity　　非公開パッケージの検証</span>
<h1>どこまで検証でき、どれだけ時間がかかるか</h1>
<div>{esc(base['version'])} → {esc(quality['version'])}　同じソースで比較</div>
<nav aria-label="ページ内リンク"><a href="#field">選定した計算</a><a href="#census">実コード全体</a>
<a href="#explore">メソッドを探す</a><a href="#build">ビルド実測</a><a href="#sources">検証条件</a></nav>
</div></header>
<main>
<div class="cards">
<div class="card">選定した計算の検証率　{badge(field_ok)}
<b>{field_rate:.2%}</b>
<p>{field['verified']} / {field['total']} 件を検証。目標は95%以上です。検証済みのうち {field['risk']} 件は例外を起こす可能性があります。</p></div>
<div class="card">通常メソッドの未確認
<b>{num(b['Unknown'])} → {num(c['Unknown'])}</b>
<p>4製品の {num(c['Total'])} 件が対象です。今回、複数の制約が残るものは {num(multi)} 件です。</p></div>
<div class="card">ビルド時間の目標　{badge(build_ok)}
<b>{build_count} / {len(workloads)} 例</b>
<p>Purity なしに比べて増加が10%以内の例です。{esc(blocked_note)}</p></div>
</div>
<section id="field"><h2>選定した計算での検証率</h2>
<p>4製品と業務例3件から、診断を見る前に選んだ静的な計算が対象です。「診断なし」と「例外の可能性」を合わせて検証済みと数えます。これは副作用に関する判断で、例外が発生しない保証は含みません。</p>
<p class="hint">表の矢印は {esc(old)} → {esc(new)} です。全メソッドへの適用率や誤診断率はこの試験からは分かりません。</p>
{table(heads,pick_rows,'選定した計算の内訳')}
{trust_note}
<p>時刻・GUID・変更可能な状態・間接呼び出しによる副作用をそれぞれ挿入し、計 {field['controls']} 件で診断を確認しました。</p>
<details><summary>選定した {field['total']} 件の診断を見る</summary>
{table(['製品・例','メソッド',old,new,'今回の診断文'],picked,'選定したメソッドごとの両版の診断','free')}</details>
<details><summary>別の利用例でも確認する</summary>
<p>次は選定分の分母に含めていません。同じ題材を使う場合でも、コードの書き方やソースを参照できるかによって判定が変わります。</p>
{table(heads,transfer,'受注例と別プロジェクトでの利用')}</details>
{example}
</section>
<section id="census"><h2>4製品の通常メソッドを同じ位置で比較</h2>
<p>宣言の形が検査対象外のものも分母に残しました。診断区分が変わったのは {num(len(moved))} 件です。
新たに {num(len(gains))} 件を検証できました（診断なし {num(n_clean)} 件、例外の可能性 {num(len(gains)-n_clean)} 件）。
検証済みから外れたのは {num(len(losses))} 件、未確認のまま主な理由や署名の説明が変わったのは {num(reasons)} 件です。</p>
{table(heads,totals,'通常メソッドと重なりのある部分集合の比較')}
<p>{esc(group_desc)}{esc(trio_text)}</p>
<p class="hint">各行には重複があります。「メソッドが型引数を取る」は <code>F&lt;T&gt;()</code> のような宣言を指し、型の側に型引数がある <code>C&lt;T&gt;.F()</code> とは分けています。</p>
</section>
<section id="explore"><h2>メソッドと未確認の理由を探す</h2>
<p>初期表示は診断区分の変化です。「今回の未確認すべて」で残件を選び、製品や制約で絞れます。ファイル名の後ろの数字は行と列です。</p>
<p class="hint">PURE001 は副作用の検出、PURE002 は例外の可能性、PURE003 は未確認です。宣言の制約は重複して数え、1つを解消しても他が残る場合があります。制約が表示されないときは診断文を参照してください。</p>
<noscript>検索とメソッド一覧には JavaScript が必要です。集計とビルド結果はそのまま読めます。</noscript>
<div class="pager"><button id="improved" type="button">新たに検証できた宣言</button>
<button id="generics" type="button">型引数を取るメソッドの未確認</button>{trio_button}</div>
<div class="filters">
<label>対象の宣言<select id="group">{features}</select></label>
<label>診断と変化<select id="kind">
<option value="changed">診断区分の変化</option>
<option value="PURE003">今回の未確認すべて</option>
<option value="gained">新たに検証できた</option>
<option value="lost">検証済みから外れた</option>
<option value="reasons">未確認の理由が変化</option>
<option value="multiple">複数の制約が残る</option>
<option value="clean">診断なし</option>
<option value="PURE002">例外の可能性</option>
<option value="PURE001">副作用を検出</option>
<option value="all">すべての診断区分</option>
</select></label>
<label>製品<select id="project"><option value="">すべての製品</option>{projects}</select></label>
<label>今回の制約（全体の件数）<select id="condition"><option value="">条件なし</option>{block_options}</select></label>
<label>キーワード<input id="search" type="search" placeholder="メソッド名、パス、診断文"></label>
</div>
<div class="pager"><strong id="count" role="status" aria-live="polite"></strong>
<button type="button" id="reset">全件表示</button><button type="button" id="back">前へ</button><button type="button" id="next">次へ</button></div>
<div class="scroll free" id="records" role="region" aria-label="絞り込んだ宣言と診断" tabindex="0">
<table><thead><tr><th scope="col">宣言と位置</th><th scope="col">{esc(old)} → {esc(new)}</th><th scope="col">今回の診断・制約と前版の診断</th></tr></thead>
<tbody id="rows"></tbody></table></div>
<p class="hint">表示する行は一度に40件です。制約を選ぶと未確認に切り替わります。検索はこのファイル内で完結します。</p>
</section>
<section id="build"><h2>ビルド時間とばらつき</h2>
<p>各例で Purity なし・前版・今回の3条件を、順序を変えて {perf['rounds']} 組測りました。受注例は3条件とも Immutability を使います。
判定は「今回 ÷ なし」の各組の比の中央値で行います。秒数は各条件の中央値なので、表の秒数の割り算とはずれる場合があります。</p>
{table(['例','なし（秒）',old+'（秒）',new+'（秒）','前版比','なし比','10%以内'],timings,'再ビルド中央値と目標判定')}
<p>正の値は負荷の増加です。{esc(blocked_note)}測定回数が限られるため、小さな差の再現性や他の環境での上限は分かりません。</p>
<h3>最小から最大までの幅とリソース消費</h3>
{table(['例','時間の前版比','時間のなし比','CPU 前版比','CPU なし比','RSS 前版比','RSS なし比'],extra,'各組の時間の変化幅とCPU時間とメモリの変化率')}
<p class="hint">CPU はユーザー時間とシステム時間の合計、RSS はプロセスごとの最大常駐メモリ量です。どちらも各組の比の中央値です。</p>
<details><summary>復元後の初回と、各組の実測を確認する</summary>
<p>初回は条件ごとに1回だけ測り、目標の判定から除いています。</p>
{table(['例','組','測定順','なし（秒）',old+'（秒）',new+'（秒）','前版比','なし比'],round_rows,'各組の実測と順序')}</details>
<details><summary>Roslyn で1文書を編集した場合の診断時間と割当量</summary>
<p>予熱後の編集ごとに1文書と続く全体の診断を取り、中央値を示します。コンパイルの準備を除き、割当量はプロセス全体で測っています。IDE の実操作の待ち時間やキャンセルへの応答は未測定です。</p>
{table(['例','版','編集回数','文書 ms','続く全体 ms','文書 KiB','続く全体 KiB'],roslyn,'Roslyn での編集後の診断')}</details>
</section></main>
<footer id="sources"><div><h2>検証条件と照合用の値</h2>
<p>ビルド SDK {esc(perf['sdk'])} / {esc(perf['os'])} / {esc(perf['architecture'])}　
試験 SDK {esc(quality['environment']['sdk'])} / {esc(quality['environment']['target'])}　
実コード調査 .NET {esc(c['Runtime'])} / Roslyn {esc(c['Roslyn'])}</p>
<p><code>{esc(' '.join(perf['build']))}</code></p>
<details><summary class="sub">実コードのソース {len(c['SourceTextSha256'])} ファイルの SHA-256</summary>
{''.join('<p>'+esc(f)+'<br><code>'+esc(v)+'</code></p>' for f,v in sorted(c['SourceTextSha256'].items()))}</details>
{''.join('<p>'+esc(x['version'])+'　コミット <code>'+esc(x['commit'])+'</code><br>パッケージ SHA-256　<code>'+esc(x['package_sha256'])+'</code></p>' for x in (base,quality))}
<p>集計元　quality.json / performance.json / baseline-census.json / census.json / baseline.log / field.log</p>
</div></footer>
<script type="application/json" id="dataset">{dataset}</script>"""
page+='<script>\nconst labels = '+json.dumps(condition_labels, ensure_ascii=False)+';\n'
page+=r"""
'use strict';
const byId = id => document.getElementById(id);
const data = JSON.parse(byId('dataset').textContent);
const group = byId('group'), kind = byId('kind'), project = byId('project'), condition = byId('condition'), search = byId('search');
const back = byId('back'), next = byId('next'), reset = byId('reset'), rows = byId('rows');
let hits = [], start = 0;
const size = 40;
const verified = code => code === 'clean' || code === 'PURE002';
function matches(row) {
  switch(kind.value){
    case 'all': return true;
    case 'changed': return row.prev !== row.now;
    case 'gained': return !verified(row.prev) && verified(row.now);
    case 'lost': return verified(row.prev) && !verified(row.now);
    case 'reasons': return row.reason;
    case 'multiple': return row.now === 'PURE003' && row.flags.includes('multiple');
    default: return row.now === kind.value;
  }
}
function filter(){
  const needle = search.value.trim().toLowerCase();
  hits = data.filter(row => (group.value === 'all' || row.flags.includes(group.value))
    && (!project.value || row.project === project.value)
    && (!condition.value || row.blockers.some(x => x.split(':')[0] === condition.value))
    && matches(row)
    && (!needle || [row.name,row.result,row.file,row.detail,row.prior].some(x => x.toLowerCase().includes(needle))));
  start = 0;
  render();
}
function tag(name, text, cls) {
  const node = document.createElement(name);
  node.textContent = text;
  if(cls) node.className = cls;
  return node;
}
function label(s) {
  const [key, n] = s.split(':');
  return (labels[key] || key) + (n !== undefined ? ' #' + (Number(n)+1) : '');
}
function state(s) {
  return tag('span',s === 'clean' ? '診断なし' : s,'status '+s);
}
function render(){
  const end = Math.min(hits.length, start+size);
  const elements = [];
  for(const row of hits.slice(start,end)){
    const tr = document.createElement('tr');
    tr.insertCell().append(tag('b',row.name),tag('small',row.project+' / '+row.result),tag('small',row.file+' ('+row.line+', '+row.col+')'));
    const change=tr.insertCell();
    change.append(state(row.prev),tag('span',' → '),state(row.now));
    const info=tr.insertCell();
    info.append(tag('div',row.detail || '診断なし'));
    if(row.blockers.length) info.append(tag('small',row.blockers.map(label).join('、')));
    if(row.prior !== row.detail) info.append(tag('small','前版　'+(row.prior || '診断なし')));
    elements.push(tr);
  }
  rows.replaceChildren(...elements);
  byId('records').scrollTop=0;
  byId('count').textContent = hits.length ? hits.length.toLocaleString('ja-JP')+' 件中 '+(start+1)+' ～ '+end+' 件' : '該当なし';
  back.disabled = start === 0;
  next.disabled = end >= hits.length;
}
next.addEventListener('click',()=>{if(start+size<hits.length){start+=size;render()}});
back.addEventListener('click',()=>{if(start>0){start-=size;render()}});
function preset(g,k){
  group.value=g;
  kind.value=k;
  project.value=search.value=condition.value='';
  filter();
}
reset.addEventListener('click',()=>preset('all','all'));
byId('improved').addEventListener('click',()=>preset('all','gained'));
byId('generics').addEventListener('click',()=>preset('generic-method','PURE003'));
if(byId('triple')) byId('triple').addEventListener('click',()=>preset('trio','PURE003'));
for(const el of [group,project]) el.addEventListener('change',filter);
condition.addEventListener('change',()=>{
  if(condition.value) kind.value='PURE003';
  filter();
});
kind.addEventListener('change',()=>{
  if(!['PURE003','multiple','reasons','all'].includes(kind.value)) condition.value='';
  filter();
});
search.addEventListener('input',filter);
filter();
</script>
</body></html>
"""
if str(dest)=='-':
    sys.stdout.write(page)
else:
    dest.write_text(page,encoding='utf-8')
