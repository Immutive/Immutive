"""Offline comparison, computed from counters and uninstrumented wall time."""
import csv,json,sys
from pathlib import Path
from statistics import median
from collections import defaultdict
root,out=map(Path,sys.argv[1:3])
def read(name):
    with (root/name).open() as f: return list(csv.DictReader(f))
data=defaultdict(lambda:defaultdict(list))
for r in read(sys.argv[3] if len(sys.argv)>3 else 'timing.csv'):
    data[r['operation']][r['mode']].append(r)
labels = {
'factory':('工場','価格変更 休憩時間の変更 保留と訂正 取消後の分岐 価格変更・32勤務256休憩 休憩変更・32勤務256休憩'),
'configuration':('設定','名称変更 上限違反と訂正 入力保留と訂正 同じ合計で行を交換 履歴と分岐 名称変更・32行 最低数変更・32行 容量変更・32行 枠数変更・32行'),
'business':('受注','顧客名の変更 数量超過と訂正 2セッションの交互参照 引当の更新 別商品の入力保留 顧客名変更・100行 数量変更・100行')}
modes=['original','prior','narrow','wide']
assert len(data)==22
counts=defaultdict(dict)
for item in read('counts.csv'): counts[item['mode'],item['operation']][item['counter'].split('.',1)[1]]=int(item['n'])
rows=[]
for app,(title,names) in labels.items():
    for op,name in zip((k for k in data if k.startswith(app+'-')),names.split(),strict=True):
        for mode in modes:
            samples=data[op][mode]
            assert [int(s['round']) for s in samples]==list(range(4))
            assert sorted(int(s['position']) for s in samples)==list(range(4))
        def vals(m,key='median_us'): return [float(s[key]) for s in data[op][m]]
        def summary(m,key='median_us'): return median(vals(m,key))
        def faster(m): return sum(y<x for x,y in zip(vals('original'),vals(m)))
        def skips(m):
            c=counts[m,op]
            if app=='factory':
                aggregate=c.get('construct.skip',0)+c.get('validate.skip',0)
                return f'集計と判定 {aggregate} 回、工場構築 {c.get("build.skip",0)} 回'
            return f'走査 {c.get("rows-skipped",0)} 行、規則 {c.get("rules-skipped",0)} 回、追加判定 {c.get("rules-extra",0)} 回'
        entry=dict(key=op,app=title,label=name,scale='・' in name,
                   times=[summary(m) for m in modes],alloc=[summary(m,'allocated_bytes') for m in modes],
                   wins=[faster(m) for m in modes],detail=[vals(m) for m in modes],
                   skip=[skips('narrow'),skips('wide')])
        rows.append(entry)
        print(op,*(round(x,2) for x in entry['times']),f"{summary('original')/summary('wide'):.2f}x",faster('wide'),int(entry['alloc'][0]),int(entry['alloc'][3]))
rules={title:json.loads((root/(app+'.json')).read_text()) for app,(title,_) in labels.items()}
if len(sys.argv)>3:
    out.write_text(json.dumps(rows,ensure_ascii=False))
    sys.exit()
import tempfile, subprocess
with tempfile.TemporaryDirectory() as t:
    extra=Path(t)/'tiered.json'
    subprocess.run([sys.executable,'-B',__file__,root,extra,'tiered.csv'],check=True,stdout=subprocess.DEVNULL)
    secondary=json.loads(extra.read_text())
    assert [r['key'] for r in secondary]==[r['key'] for r in rows]
template=Path(__file__).with_name('view.html').read_text()
individual=''
if (root/'individual.csv').exists():
    other=defaultdict(lambda:defaultdict(list))
    for r in read('individual.csv'):
        other[r['operation']][r['mode']].append(float(r['median_us']))
    assert len(other)==9
    cells=[]
    for row in rows:
        if row['key'] not in other: continue
        sample=other[row['key']]
        assert len(sample)==4 and all(len(a)==4 for a in sample.values())
        elapsed=''.join(f'<td>{median(sample[m]):.2f}</td>' for m in ('original','wide','rules'))
        wins=sum(b<a for a,b in zip(sample['original'],sample['rules']))
        cells.append(f'<tr><th>{row["label"]}</th>{elapsed}<td>{wins} / 4</td></tr>')
    individual="""<h2>別の追試　Invariants の開発版を使うとどうなるか</h2>
    <p>設定アプリで PR #543 の個別評価 API を利用。規則の式を複製せず、選んだものを直接呼べました。9操作の省略・判定数は広範囲版と一致しています。以下は別に実行した4試行の中央値（µs）。上の絞り込みの対象外です。</p>
    <div class="scroll" tabindex="0"><table><thead><tr><th>設定の操作</th><th>通常</th><th>広範囲</th><th>個別 API</th><th>個別 API が通常より短縮</th></tr></thead>
    <tbody>""" + ''.join(cells) + '</tbody></table></div>'
template=template.replace('<!--INDIVIDUAL-->',individual)
out.write_text(template.replace('/*DATA*/',json.dumps([rows,secondary],ensure_ascii=False)).replace('/*RULES*/',json.dumps(rules,ensure_ascii=False)))
