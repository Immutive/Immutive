"""Count first diagnostics on identical methods and separate reason changes."""
from collections import Counter
import json
from pathlib import Path
import sys

def read(path):
    report=json.loads(path.read_bytes())
    methods={tuple(m[k] for k in ('Project','File','Line','Column','Method','Result')):m for m in report['Methods']}
    if len(methods)!=report['Total']:
        raise ValueError('Duplicate keys or lost inputs')
    return report['SourceTextSha256'],methods

folder=Path(sys.argv[1])
sha,b=read(folder/'baseline-census.json')
other,c=read(folder/'census.json')
if sha!=other or b.keys()!=c.keys() or any(b[k]['Features']!=c[k]['Features'] for k in b):
    raise ValueError('Different inputs')
init='type initialization may have effects'
groups={'全件':list(b)}
for feat in ['instance','generic-owner','generic-method']:
    groups[feat]=[k for k,m in b.items() if feat in m['Features']]
for detail in ['parameter','generic method constraints or shape','receiver is not a verified read-only input']:
    groups['旧版の理由 / '+detail]=[k for k,m in b.items() if m['SignatureDetail']==detail]
groups['旧版の理由 / 型初期化']=[k for k,m in b.items() if m['Reason']==init]
def diagnosis(group,data):
    counts=Counter(data[k]['Diagnostic'] for k in group)
    return ' | '.join(str(counts[x]) for x in ['clean','PURE002','PURE001','PURE003'])
print('''# 同一メソッドに対する検証範囲

通常メソッド全件のうち、注目した条件ごとの集計。instance はインスタンスメソッド、generic-owner はジェネリック型内のメソッド、generic-method はそれ自身が型引数を取るメソッド。条件は重なる。旧版の理由は、beta.8 の先頭の診断で対象を固定した。

| 条件 | 総数 | 版 | 診断なし | 例外の可能性 | 副作用検出 | 未確認 |
| --- | ---: | --- | ---: | ---: | ---: | ---: |''')
for name,keys in groups.items():
    for version,data in [('beta.8',b),('beta.9',c)]:
        print(f'| {name} | {len(keys)} | {version} | {diagnosis(keys,data)} |')
print('\n## 診断の変化\n')
changes=Counter((b[k]['Diagnostic'],c[k]['Diagnostic']) for k in b if b[k]['Diagnostic']!=c[k]['Diagnostic'])
for (old,new),n in sorted(changes.items()):
    print(f'- {old} → {new} は {n} 件')
different=sum(b[k]['Diagnostic']==c[k]['Diagnostic']=='PURE003' and
              (b[k]['Reason'],b[k]['SignatureDetail'])!=(c[k]['Reason'],c[k]['SignatureDetail']) for k in b)
print(f'- 未確認のまま理由の分類が変わったものは {different} 件')
print('\n## beta.9 で残った主な理由\n')
for (reason,detail),n in Counter((m['Reason'],m['SignatureDetail']) for m in c.values() if m['Diagnostic']=='PURE003').most_common(12):
    print(f'- {detail or reason} が {n} 件')
print('\n判定には各メソッドの主診断を使う。未確認から例外の可能性に変わったケースを、診断なしには含めない。副作用を検出したものは純粋と判定した数に含めない。')
print('\n## 未確認が集中したファイル\n')
print('対象ファイルの最初の理由を集計した。ファイル内の全件が一つの実装変更で解決するとは限らない。')
for detail in ['parameter','receiver is not a verified read-only input','generic method constraints or shape',init]:
    counts=Counter(m['File'] for m in c.values() if m['Diagnostic']=='PURE003' and (m['SignatureDetail'] or m['Reason'])==detail)
    print(f'\n### {detail}\n')
    for file,n in counts.most_common(5):
        print(f'- {n} 件　`{file}`')
