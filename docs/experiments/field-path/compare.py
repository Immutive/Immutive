"""Summarize paired trials into Markdown and a self-contained, filterable HTML table."""
import csv
import json
from pathlib import Path
import statistics as stats

expected = {}
for filename in ['operations.csv', 'tiered.csv', 'replay.csv', 'collect.csv', 'scale.csv', 'dual.csv']:
    with Path(filename).open() as stream:
        for row in csv.DictReader(stream):
            observation = row['result'], row['n']
            if expected.setdefault(row['operation'], observation) != observation:
                raise ValueError((filename, row))
            if not float(row['min_us']) <= float(row['median_us']) <= float(row['max_us']):
                raise ValueError((filename, row))

labels = {
    'factory': ['工場', 'price=価格', 'break=休憩', 'pending=保留と訂正', 'branch=履歴の分岐',
                'scaled-price=価格（32勤務）', 'scaled-break=休憩（32勤務）'],
    'configuration': ['設定', 'name=名称', 'limit=上限', 'pending=保留と訂正', 'history=履歴',
                      'same-total=同じ合計', 'name-32=名称（32行）', 'minimum-32=最低数（32行）',
                      'capacity-32=容量（32行）', 'slots-32=割当（32行）'],
    'business': ['受注', 'customer=顧客名', 'pending-sku=商品入力の保留', 'refresh=外部更新',
                 'repair=訂正', 'sessions=別の編集', 'customer-100=顧客名（100行）', 'quantity-100=数量（100行）']
}
modes = ('original','checkpoint','reuse')
def summarize(filename, out, condition):
    data = {}
    for row in csv.DictReader(Path(filename).open()):
        key = (row['operation'], row['mode'], int(row['round']))
        if key in data:
            raise ValueError(key)
        data[key] = (float(row['median_us']),int(row['allocated_bytes']))
    if len(data) != 22 * 6 * 3:
        raise ValueError('Expected six trials of 22 operations in three builds')

    table = []
    md = ['| 業務 | 操作 | 従来 µs | 目印だけ µs | 経路も再利用 µs | 短縮回数 | 従来 B | 目印だけ B | 経路も再利用 B |',
          '|---|---|---:|---:|---:|---:|---:|---:|---:|']
    for domain, (title, *names) in labels.items():
        for entry in names:
            op, name = entry.split('=')
            key = f'{domain}-{op}'
            samples = [[data[key, mode, trial] for trial in range(6)] for mode in modes]
            times = [stats.median(t for t, b in s) for s in samples]
            sizes = [stats.median(b for t, b in s) for s in samples]
            wins = sum(c[0]<a[0] for a,c in zip(samples[0], samples[2]))
            md.append(f'| {title} | {name} | '+ ' | '.join([*(f'{t:.2f}' for t in times), f'{wins}/6', *(f'{b:,.0f}' for b in sizes)])+' |')
            table.append((domain,title,name,times,sizes,wins,samples))
    Path(out).write_text('# 22操作の比較（#560） · '+condition+'\n\n[測定方法と限界](README.ja.md) ・ [全試行]('+filename+')\n\n値は6試行の中央値。短縮回数は経路も再利用する版が従来より短かった組数。目印だけの版もアプリは目印を取得しない。\n\n'+'\n'.join(md)+'\n')
    for metric in (3,4):
        print('less / equal / more', *(sum((v[metric][2]>v[metric][0])-(v[metric][2]<v[metric][0])==i for v in table) for i in (-1,0,1)))
    print('all faster, slower', *(sum(v[5]==i for v in table) for i in (6,0)))
    return table

on = summarize('tiered.csv', 'tiered.ja.md', '段階コンパイル有効')
off = summarize('operations.csv', 'comparison.ja.md', '段階コンパイル無効')
for i in range(22):
    assert on[i][:3] == off[i][:3]
    if on[i][5] == off[i][5] and on[i][5] in (0,6):
        print('consistent', on[i][1], on[i][2], on[i][5])

def replay(filename, out, condition):
    data = {}
    for row in csv.DictReader(Path(filename).open()):
        key = row['operation'], int(row['batch']), row['mode'], int(row['round'])
        if key in data or not (float(row['min_us']) <= float(row['median_us']) <= float(row['max_us'])):
            raise ValueError(row)
        data[key] = float(row['median_us']), int(row['allocated_bytes'])
    if len(data) != 9 * 6 * 2 * 4:
        raise ValueError('Expected six trials of four batches of nine operations for each of two builds')
    md = ['# 同じ設定操作を4周した場合 · '+condition, '',
          '[測定方法と限界](README.ja.md) ・ [全試行]('+filename+')', '',
          '各周は6組の時間と割り当ての中央値。時間が短かった組数と長かった組数は個別に集計した。周ごとに測定する9操作の順番は同じ。','',
          '| 設定操作 | 周 | 変更前 µs | 変更後 µs | 短縮 | 延長 | 変更前 B | 変更後 B |',
          '|---|---:|---:|---:|---:|---:|---:|---:|']
    changes = {}
    for entry in labels['configuration'][1:]:
        op, name = entry.split('=')
        key = 'configuration-'+op
        changes[key] = []
        for batch in range(4):
            x, y = [[data[key, batch, mode, trial] for trial in range(6)] for mode in ('base', 'candidate')]
            times = [stats.median(t for t, b in series) for series in (x,y)]
            sizes = [stats.median(b for t, b in series) for series in (x,y)]
            wins = sum(a[0]>b[0] for a,b in zip(x,y))
            losses = sum(a[0]<b[0] for a,b in zip(x,y))
            changes[key].append(losses)
            md.append(f'| {name} | {batch+1} | '+ ' | '.join([*(f'{t:.2f}' for t in times), f'{wins}/6', f'{losses}/6', *(f'{b:,.0f}' for b in sizes)])+' |')
    Path(out).write_text('\n'.join(md)+'\n')
    print(filename, 'slower', {k:sum(v) for k,v in changes.items()})
    return changes

def overview(table):
    lower = sum(x[4][2] < x[4][0] for x in table)
    higher = sum(x[4][2] > x[4][0] for x in table)
    faster = sum(x[3][2] < x[3][0] for x in table)
    slower = sum(x[3][2] > x[3][0] for x in table)
    return f'全22操作の中央値で、割り当てが減ったのは {lower} 件、増えたのは {higher} 件。時間は {faster} 件で短縮、{slower} 件で延長しました。'

repeated = replay('replay.csv', 'replay.ja.md', '通常の GC')
forced = replay('collect.csv', 'collect.ja.md', '各周の間に GC を実行')
def scale():
    data = {}
    for row in csv.DictReader(Path('scale.csv').open()):
        key = row['operation'], row['mode'], int(row['round']), int(row['batch'])
        if key in data:
            raise ValueError(key)
        data[key] = float(row['median_us'])
    if len(data) != 6 * 3 * 8 * 4:
        raise ValueError('Expected six trials of eight batches of four operations for each of three builds')
    modes = ('base','checkpoint','candidate')
    md = ['# 設定32行だけで8周した場合', '', '[測定方法と限界](README.ja.md) ・ [全試行](scale.csv) ・ [GC 記録](gc.txt)', '',
          '同じ9操作を繰り返した追試とは呼出し順や事前の処理が異なる。6回起動 × 8周の48組の中央値。延長は経路を再利用する版が遅かった組数。','',
          '| 操作 | 変更前 µs | 目印だけ µs | 経路も再利用 µs | 変更前に対して延長 | 目印だけに対して延長 |',
          '|---|---:|---:|---:|---:|---:|']
    for entry in labels['configuration'][-4:]:
        op, name = entry.split('=')
        samples = [[data['configuration-'+op, m, r, b] for r in range(6) for b in range(8)] for m in modes]
        md.append(f'| {name} | '+ ' | '.join([*(f'{stats.median(series):.2f}' for series in samples),
            *(f'{sum(x>y for x,y in zip(samples[2],series))}/48' for series in samples[:2])])+' |')
    gc = {}
    for line in Path('gc.txt').read_text().splitlines():
        trial, mode, batch, label, *metrics = line.split()
        if label != 'gc' or (mode,int(trial),int(batch)) in gc:
            raise ValueError(line)
        gc[mode,int(trial),int(batch)] = tuple(map(int,metrics))
    md += ['', '世代別 GC 回数は全試行の合計。ヒープは8周目の最後に読み取った直近の GC 時点のサイズの中央値で、アプリが保持する入力や編集情報だけの量は示さない。', '',
           '| 版 | Gen0 | Gen1 | Gen2 | 直近のヒープ B |', '|---|---:|---:|---:|---:|']
    for mode, label in zip(modes, ['変更前','目印だけ','経路も再利用']):
        values = [gc[mode,r,b] for r in range(6) for b in range(8)]
        md.append(f'| {label} | '+' | '.join([*(str(sum(x[i] for x in values)) for i in (0,1,2)),
                    f'{stats.median(x[3] for x in values[7::8]):,.0f}'])+' |')
    Path('scale.ja.md').write_text('\n'.join(md)+'\n')


scale()
dual = replay('dual.csv', 'dual.ja.md', '論理 CPU 2個を割り当て')

def losses(source,key):
    return str(sum(source['configuration-'+key+'-32']))+' / 24 組'

page = """<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>編集の割り当てと時間 | Immutive</title>
<style>
*{box-sizing:border-box}body{margin:auto;max-width:1100px;padding:3vw;background:#f6f7f4;color:#142539;font:16px/1.65 system-ui,sans-serif;font-variant-numeric:tabular-nums}
h1{margin:0;font-size:clamp(1.6rem,4vw,2.3rem);letter-spacing:-.03em}h2{font-size:1.15rem;margin:0 0 .55rem}header{border-top:.3rem solid #136957;padding-top:1rem}small,summary{color:#40586a}
label{display:flex;flex-direction:column;font-size:.85rem;font-weight:600}select{font:inherit;color:inherit;background:white;border:1px solid #8b9f9c;padding:.6rem;border-radius:.35rem;max-width:100%}
nav,section{display:flex;gap:1rem;flex-wrap:wrap;margin:1rem 0}article{background:#fff;border:1px solid #d8dfdc;border-radius:.6rem;padding:1rem;flex:1;min-width:min(340px,100%)}i{display:block;background:#497392;height:.7rem;border-radius:2px}
.row{display:flex;justify-content:space-between;margin:.75rem 0 .35rem}b,em{font-style:normal;color:#116552}em.bad{color:#a53519}table{width:100%;border-collapse:collapse}td,th{padding:.55rem;text-align:right;white-space:nowrap;border-bottom:1px solid #dfe5e1}td:first-child,th:first-child{text-align:left}button{appearance:none;font:inherit;background:none;color:#155f79;border:0;padding:0;cursor:pointer;text-decoration:underline;text-underline-offset:4px}tr.chosen{background:#e3f0ea}a{color:#155f79}summary{cursor:pointer}</style>
<header><small>IMMUTIVE　/　STRUCTURALVIEW　 ·　#553　#560</small><h1>入力のたびに、何を作り直したか</h1>
既存3アプリの22操作。編集先を確かめるために作っていた経路を、同じ下書きで直前の1件だけ再利用します。</header>
<nav><label>段階コンパイル<select id="tier"><option>有効</option><option>無効</option></select></label><label>アプリ<select id="domain"><option value="">すべて</option><option value="factory">工場</option><option value="configuration">設定</option><option value="business">受注</option></select></label><label>詳しく見る操作<select id="op"></select></label><label>表示順<select id="sort"><option>実行順</option><option>割り当て削減が大きい順</option><option>時間が悪化した順</option></select></label></nav>
<p id="overview"></p>
<div id="detail"></div>
<article><h2>操作別の結果</h2><div style="overflow:auto"><table><thead><tr><th>操作</th><th>従来 µs</th><th>再利用 µs</th><th>短縮した組</th><th>割り当て増減 B</th></tr></thead><tbody id="items"></tbody></table></div></article>
<section><article><h2>割り当てが減っても遅くなった例</h2>
段階コンパイル有効の操作一覧から、設定32行の容量と割当の変更を追試しました。新旧を同じ SDK で作り、同一プロセスで設定9操作を4周した追試では、実行環境によって悪化の度合いが変わりました。
<details><summary>変更後の方が遅かった組数</summary>
<div style="overflow:auto"><table><thead><tr><th>条件</th><th>容量</th><th>割当</th></tr></thead><tbody>
<tr><td>通常</td><td>__通常CAPACITY__</td><td>__通常SLOTS__</td></tr>
<tr><td>周の間に GC</td><td>__強制CAPACITY__</td><td>__強制SLOTS__</td></tr>
<tr><td>論理 CPU 2 個</td><td>__CPUCAPACITY__</td><td>__CPUSLOTS__</td></tr></tbody></table></div>
<small>段階コンパイル有効で各6組を4周。各周で9操作の順序は固定。通常と周の間に GC の条件は論理 CPU 1 個です。強制 GC の時間は含みません。各組内の周は互いに独立ではありません。</small></details></article>
<article><h2>何を省けたか</h2>
同じ欄への書き込みでは、編集先を示す経路の作成と定義の再解決を省けました。一般の規則や集計は毎回従来通りです。別の在庫例では新しい編集の開始が736 → 752 Bに増加。2欄を交互に直すと1回あたり約1,012 Bで変化はありませんでした。</article></section>
<p><small>Linux x64 / .NET 10.0.16 / Release。段階コンパイルの有効・無効を切り替えて比較できます。操作ごとに7区間の中央値を取り、6回の起動順を入れ替えた試行の中央値を表示。描画、保存、初回の構築は対象外です。時間の差が小さい場合は、各試行のばらつきも確認してください。自動で規則や集計を省いた件数は含みません。</small></p>
<a href="https://github.com/Immutive/Immutive/issues/560">再現条件と制約を読む</a>
<script>
const trials = __DATA__; let data=trials[0];
const el = x=>document.getElementById(x);
const f = x=>x.toLocaleString('ja-JP',{maximumFractionDigits:2});
const labels = ['従来','目印の API を追加','経路も再利用'];
function chart(a,k,u) {
 const d=a[2]-a[0], max=Math.max(...a,1);
 return '<article><h2>'+k+'　<em class="'+(d>0?'bad':'')+'">'+(d>0?'+':'')+f(d)+' '+u+'</em></h2>'+a.map((x,i)=>'<div class="row"><span>'+labels[i]+'</span><strong>'+f(x)+' '+u+'</strong></div><i style="background:'+['#869aab','#5376a5','#147762'][i]+';width:'+x/max*100+'%"></i>').join('')+'</article>';
}
function render() {
 el('overview').textContent=__OVERVIEW__[el('tier').selectedIndex];
 const pick=+el('op').value, [_,title,name,t,b,w,s]=data[pick];
 el('detail').innerHTML='<h2>'+title+'　'+name+'</h2><b>6組のうち '+w+' 組で短縮。</b> 最初と最後の版の差を表示します。いずれの版も利用側は目印を取得しません。<section>'+chart(t,'時間','µs')+chart(b,'割り当て','B')+'</section><details><summary>試行ごとの時間を確認（µs）</summary><div style="overflow:auto"><table><tr><th>版</th>'+[1,2,3,4,5,6].map(x=>'<th>'+x+'組</th>').join('')+'</tr>'+s.map((x,i)=>'<tr><td>'+labels[i]+'</td>'+x.map(a=>'<td>'+f(a[0])+'</td>').join('')+'</tr>').join('')+'</table></div></details><p>同じ列の別の行でも定義経路を使えます。値や行の識別は毎回確認します。違う列を交互に直すと経路の比較が増え、再利用が効きにくくなります。</p>';
 let list = data.filter(x=>!el('domain').value||x[0]===el('domain').value);
 const mode=el('sort').selectedIndex;
 if(mode) {const delta=x=>mode===1?x[4][0]-x[4][2]:x[3][2]-x[3][0]; list.sort((a,b)=>delta(b)-delta(a))}
 el('items').innerHTML=list.map(x=>{let i=data.indexOf(x),d=x[4][2]-x[4][0];return '<tr class="'+(pick===i?'chosen':'')+'"><td><button data-id="'+i+'">'+x[1]+'　'+x[2]+'</button></td><td>'+f(x[3][0])+'</td><td>'+f(x[3][2])+'</td><td>'+x[5]+'/6</td><td><em class="'+(d>0?'bad':'')+'">'+(d>0?'+':'')+f(d)+'</em></td></tr>'}).join('');
}
function choose() {
 el('op').innerHTML=data.map((x,i)=>!el('domain').value||el('domain').value===x[0]?'<option value="'+i+'">'+x[1]+'　'+x[2]+'</option>':'').join('');
 render();
}
el('items').onclick=e=>{if(e.target.dataset.id){el('op').value=e.target.dataset.id;render();el('op').focus();}};
el('tier').onchange=()=>{data=trials[el('tier').selectedIndex];render()};el('domain').onchange=choose;el('op').onchange=render;el('sort').onchange=render;choose();
</script></html>"""
for name, source in [('通常',repeated),('強制',forced),('CPU',dual)]:
    page = page.replace('__'+name+'CAPACITY__',losses(source,'capacity')).replace('__'+name+'SLOTS__',losses(source,'slots'))
page = page.replace('__DATA__', json.dumps([on,off],ensure_ascii=False))
page = page.replace('__OVERVIEW__', json.dumps([overview(on),overview(off)],ensure_ascii=False))
Path('comparison.html').write_text(page)
