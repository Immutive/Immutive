"""Inspect every matched observation. Ratios of marginal medians are different."""
from pathlib import Path
from statistics import median
import json
import sys
data=json.loads(Path(sys.argv[1]).read_bytes())
print('# 組ごとの増減\n')
print('同じ組で rc.2 を各基準で割ったときの増減率（%）。順序は [元の記録](performance.json) の samples に対応する。各列の中央値を別々に丸めている。経過時間は実時間、CPU はプロセスの消費時間、RSS は最大常駐メモリ。\n')
print('|例|指標|基準|1|2|3|4|5|6|中央値|\n|---|---|---|---:|---:|---:|---:|---:|---:|---:|')
for w in data['workloads']:
    for metric,label in [('elapsed_ns','経過時間'),('cpu_ns','CPU'),('max_rss_kib','RSS')]:
        for denom,name in [('control','未導入'),('baseline','rc.1')]:
            values=[100*(s['package'][metric]/s[denom][metric]-1) for s in w['samples']]
            assert len(values)==6
            print('|'+w['name']+'|'+label+'|'+name+'|'+'|'.join(f'{x:+.2f}' for x in [*values,median(values)])+'|')
