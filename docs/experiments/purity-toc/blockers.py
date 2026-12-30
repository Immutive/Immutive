"""Separate overlapping declaration constraints from actual diagnostic transitions."""
from collections import Counter
from pathlib import Path
import json
import sys

folder=Path(sys.argv[1])
def read(file):
    raw=json.loads((folder/file).read_bytes())
    methods={tuple(m[s] for s in ("Project","File","Line","Column","Method","Result")):m for m in raw["Methods"]}
    if len(methods)!=raw["Total"]:
        raise ValueError("Wrong method identity")
    return raw,methods
before,b=read('baseline-census.json')
after,c=read('census.json')
assert before['SourceTextSha256']==after['SourceTextSha256'] and b.keys()==c.keys()
assert before['DeclarationBlockers'] and after['DeclarationBlockers']
def kind(code):
    return code.partition(':')[0]
unknown={k:m['Blockers'] for k,m in c.items() if m['Diagnostic']=='PURE003'}
assert len(unknown)==after['Unknown']
sizes=Counter(-1 if codes is None else len(codes) for codes in unknown.values())
reasons=Counter(kind(code) for codes in unknown.values() for code in codes or [])
by_row={k:tuple(sorted(set(map(kind,codes or [])))) for k,codes in unknown.items()}
combinations=Counter(codes for codes in by_row.values() if codes)
multiple=sum(n for size,n in sizes.items() if size>1)
assert after['MultipleBlockers']==multiple
assert reasons==after['DeclarationBlockers']
print('# 未確認の理由の重なり\n')
print(f"4製品の通常メソッド {len(c):,} 件から rc.2 で PURE003 の {len(unknown):,} 件を取り出した。"
      f"うち {multiple:,} 件で制約を複数記録した。"
      f"情報がないものは {sizes[-1]} 件、宣言の制約を検出しなかったものは {sizes[0]} 件。"
      "判定の最初の理由だけでは見えない制約がある。")
print('\n制約のない行でも本体や依存先まで検査できたとは限らない。'
      '型初期化と各引数は宣言から個別に点検しているため、主診断の分類とは一致しない場合がある。'
      '宣言上の制約をすべて取り除けても、その件数がそのまま検証数の増加にはならない。')
print('\n| 制約 | 延べ件数 | メソッド数 | この種類だけのメソッド |\n|---|---:|---:|---:|')
for code,n in reasons.most_common():
    print(f"| {code} | {n:,} | {sum(code in codes for codes in by_row.values()):,} | {combinations[(code,)]:,} |")
print('\n引数ごとに一度ずつ数える。たとえば引数0と1の制約は延べ2件、1メソッド、1種類になる。'
      'limit は解析予算の上限、truncated は引数32個の調査上限を表す。')
print('\n## よく重なる制約\n')
for codes,n in Counter({k:n for k,n in combinations.items() if len(k)>1}).most_common(8):
    print(f"- {' ＋ '.join(codes)} が {n:,} 件")
print('\n## 最初の理由を越えた後\n')
print('| rc.1 の理由 | 対象 | 主診断が変化 | 別の理由で未確認 | 同じ理由で未確認 | 未確認で制約が複数 |\n|---|---:|---:|---:|---:|---:|')
def cause(m):
    return m['SignatureDetail'] or m['Reason']
for label,reason in [('引数','parameter'),('インスタンス','receiver is not a verified read-only input'),
                     ('型初期化','type initialization may have effects'),('型引数','generic method constraints or shape')]:
    group=[k for k,m in b.items() if m['Diagnostic']=='PURE003' and cause(m)==reason]
    after=[k for k in group if k in unknown]
    moved=sum(cause(c[k])!=reason for k in after)
    mult=sum(len(unknown[k] or [])>1 for k in after)
    print(f'| {label} | {len(group)} | {len(group)-len(after)} | {moved} | {len(after)-moved} | {mult} |')
print('\n右端の列は未確認の2列と重なる。各メソッドの実際の変化は [一覧](methods.csv) の Blockers、Reason、Message で確認できる。')
