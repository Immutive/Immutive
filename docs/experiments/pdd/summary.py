from pathlib import Path
from statistics import median
import json
data=Path(__file__).parent
r=json.loads((data/'evidence/quantity.json').read_text())
print('Z3',r['z3'],'SDK',r['sdk'])
def times(name, items):
    seq=list(items)
    print(name, 'min/median/max',*(round(x,4) for x in [min(seq),median(seq),max(seq)]))
for label in ['main','release']:
    d=r[label]
    print(label,d['commit'],d['generated_lines'],'lines',d['generated'])
    print('build (ms)',d['build_ms'])
    times('extract (ms)',(x['elapsed'] for x in d['extract']))
    times('construct (ms)',(x['formula_ms'] for x in d['solver']))
    times('all queries (ms)',(x['total_ms'] for x in d['solver']))
    times('universal (ms)',(x['queries']['universal_unsigned_diff']['solve_ms'] for x in d['solver']))
    times('other 13 incl. setup (ms)',(x['total_ms']-x['queries']['universal_unsigned_diff']['solve_ms'] for x in d['solver']))
    if 'scores' not in d: continue
    print(d['scores'],d['holdout'],d['replayed'])
    for k,v in d['replay_process_ms'].items():times(k+' process (ms)',v)
    for inp in (2,4):
        for name in ('original','unsigned'):
            g=[x for x in d['bench'] if x['inputs'][1]==inp and x['Name']==name]
            times(str(inp)+' '+name+' ns',(a['ns'] for a in g))
            print('B/op',median(a['bytes'] for a in g))
p=json.loads((data/'pulse/results.json').read_text())
for case in p['cases']:
    t=case['seconds']
    print(case['case'],round(sum(t[k] for k in ['translate','fstar','trust','il']),3),round(t['build']+t['replay'],3))
changes=json.loads((data/'evidence/maintenance.json').read_text())
for key in ('build_ms','boundary_ms','query_ms'):
    vals=[c[key] for c in changes]
    print(key,'total',round(sum(vals),3),'median',round(median(vals),3))
