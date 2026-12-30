from pathlib import Path
from statistics import median
from collections import defaultdict

pairs = defaultdict(dict)
for row in Path('native.txt').read_text().splitlines():
    if row[0].isdigit():
        m, p, k, mode, index, *values = row.split()
        pairs[m,p,mode][int(index)] = list(map(float,values))

print('machines products method paste pending apply pending total allocated wins(apply) wins(total)')
for (m,p,mode), rounds in pairs.items():
    other = pairs[m,p,'scan']
    if len(rounds) != 6 or len(other) != 6:
        raise RuntimeError('Missing paired measurement')
    print(m,p,mode, *(f'{median(v):.3f}' for v in zip(*rounds.values())),
          *(sum(values[i] < other[key][i] for key,values in rounds.items()) for i in [2,4]))

print('machines products operation before_ms after_ms before_B after_B')
groups = defaultdict(lambda: defaultdict(list))
for row in Path('product/results.txt').read_text().splitlines():
    group,m,p,action,_,time,size = row.split()
    groups[m,p,action][group].append((float(time),int(size)))
for (m,p,action), modes in groups.items():
    if sorted(map(len, modes.values())) != [6,6]:
        raise RuntimeError('Missing product measurement')
    print(m,p,action,*(f'{median(r[i] for r in modes[g]):.5f}' for i in [0,1] for g in ['before','after']))
