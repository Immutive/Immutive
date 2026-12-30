"""Validate the paired input identities and report the two additional edit trials."""
from statistics import median
from summarize import read, check, table, percent

main, short, arms = (read(p) for p in ('performance.json','small.json','isolated.json'))
for replay in [short, arms]:
    check(replay['versions'] == main['versions'], 'Different binaries')
    check(replay['immutability_sha256'] == main['legacy']['immutability_sha256'], 'Different companion')
check(arms['modules']['selection']==read('selection/results.json')['dll_sha256'][1], 'Different selection')
rows = []
for name, record in short['workloads'].items():
    check(len(record['pairs']) == 6, 'Expected six pairs')
    for phase in ['initial','edits']:
        for what in ['document','subsequent_build']:
            summary = record['summary'][phase]
            v = summary[what+'_ms']
            rows.append([name,phase,what,f"{v['baseline']:.2f}",f"{v['candidate']:.2f}",percent(v['paired_percent']),
                         v['pairs_lower'],percent(summary[what+'_allocated_bytes']['paired_percent'])])
print('## 8か所と受注例を再測定した6組\n')
print(table(['対象','段階','範囲','beta.5 ms','beta.6 ms','時間差','短い組','割り当て差'],rows))
groups=arms['groups']
check(len(groups) == 4 and all(len(set(g['order'][i] for g in groups)) == 4 for i in range(4)), 'Slots')
check(len({tuple(g['order'][i:i+2]) for g in groups for i in range(3)})==12,'Predecessors')
def cost(group, variant, key):
    run=group[variant]
    if key in run['process']:
        return run['process'][key]
    return median(s[key] for s in run['edits'])
def change(variant, key):
    rates=[cost(g,variant,key)/cost(g,'baseline',key) for g in groups]
    return percent(100*(median(rates)-1))
rows = []
for variant in ['baseline','selection','generics','package']:
    for what in ['document','subsequent_build']:
        t=what+'_ms'
        med=median(cost(g,variant,t) for g in groups)
        rows.append([variant,what,f"{med:.2f}",change(variant,t),
                     sum(cost(g,variant,t)<cost(g,'baseline',t) for g in groups) if variant!='baseline' else '―',
                     change(variant,what+'_allocated_bytes'),change(variant,'cpu_ns')])
print('## 受注例の変更を分けた4組\n')
print(table(['条件','範囲','時間 ms','時間差','短い組','割り当て差','プロセス CPU 差'], rows))
