"""Track outcomes for cohorts fixed by the first report. Never equate a reason change with proof."""
from collections import Counter
import json
from pathlib import Path
import sys

def read(filename):
    data = json.loads(Path(filename).read_bytes())
    rows = {tuple(item[k] for k in ('Project', 'File', 'Line', 'Column', 'Method', 'Result')): item
            for item in data['Methods']}
    if len(rows) != data['Total'] or data['Total'] != len(data['Methods']):
        raise ValueError("Missing or duplicate declaration")
    return data, rows

old, before = read(sys.argv[1])
new, after = read(sys.argv[2])
for field in ['Roslyn', 'Runtime', 'SourceTextSha256']:
    if old[field] != new[field]:
        raise ValueError('Different inputs: '+field)
if before.keys() != after.keys() or any(before[k]['Features'] != after[k]['Features'] for k in before):
    raise ValueError("Different method population")

def constraints(m):
    return {code.partition(':')[0] for code in m['Blockers'] or []}
def summary(rows, group):
    return sorted(Counter(rows[k]['Diagnostic'] for k in group).items())
trio = [k for k,m in before.items() if constraints(m) == {'parameter','receiver','result'}]
method = [k for k,m in before.items() if 'generic-method' in m['Features']]
print("Compiler", old['Roslyn'], "Runtime", old['Runtime'])
print("Common constraints, by filename:", Counter(Path(k[1]).name for k in trio).most_common(8))
print("Group overlap", len(set(trio).intersection(method)))
for label, group in [('Ordinary',before), ('Only parameter, receiver and result',trio), ('Method type parameters',method)]:
    print(label,len(group))
    print('  Before',summary(before,group))
    print('  After ',summary(after,group))
    print('  Primary result transitions', sorted(Counter((before[k]['Diagnostic'],after[k]['Diagnostic'])
                                                        for k in group if before[k]['Diagnostic']!=after[k]['Diagnostic']).items()))
for k in sorted(before):
    a,b=before[k],after[k]
    if a['Diagnostic']==b['Diagnostic']:
        continue
    print(k[1]+':'+str(k[2]), k[4], a['Diagnostic'], '->', b['Diagnostic'], *([b['Message']] if b['Message'] else []))
