"""Check sample counts and summarize each process independently."""
import csv
from pathlib import Path
from statistics import median

folder = Path(__file__).resolve().parent / 'results'

def load(name):
    with (folder / name).open() as f:
        return list(csv.DictReader(f))

def distribution(rows, field, samples):
    values = [float(r[field]) for r in rows if r[field]]
    if len(values) != samples:
        raise ValueError((rows[0], field, len(values)))
    return [round(fn(values), 2) for fn in (median, min, max)]

with (folder / 'summary.csv').open('w') as file:
    out = csv.writer(file, lineterminator='\n')
    out.writerow(['runtime','case','phase','mode','ns','min_ns','max_ns','allocated_B','min_B','max_B',
                  'live_B','min_live_B','max_live_B'])
    for version in (10, 11):
        groups = {}
        for row in load(f'runtime-{version}.csv'):
            key = row['case'], row['phase'], row['mode']
            groups.setdefault(key, []).append(row)
        if len(groups) != 4 * (8*3 + 6) + 10:
            raise ValueError(f'Missing cases in {version}: {len(groups)}')
        for key, rows in groups.items():
            ns = distribution(rows,'ns',8)
            allocated = distribution(rows,'allocated_B',8)
            if key[:2] == ('none', 'stage') and key[2] in ('A','B','C') and allocated[2] != 0:
                raise ValueError(f'Unexpected allocation before an edit: {key}')
            live = distribution(rows,'live_B',3) if key[1] in ('apply','total') else ['']*3
            out.writerow([version,*key,*ns,*allocated,*live])
            if key[1] in ('apply','total'):
                print(version, *key, ns, allocated[0], live[0])
builds = load('build.csv')
for key in ['base', 'off', 'A', 'B', 'C', 'D']:
    rows = [row for row in builds if row['case']==key]
    print(key, distribution(rows,'clean_ms',3), distribution(rows,'edit_ms',3))

counts = load('counts.csv')
expected = {
    # root checks, generated factory calls, explicit rules, new nodes, unchanged, shared
    'none': (1,1,2,2,2,2), 'one': (1,1,2,3,1,1), 'batch': (1,1,2,4,0,0),
    'reject': (1,2,4,None,None,None), 'all32': (1,1,2,34,0,0),
    'order': (1,1,1,4,0,0), 'stock-fail': (1,1,1,None,None,None),
    'budget': (0,1,2,1,None,None), 'allocation': (0,1,1,1,None,None),
    'delivery': (0,2,2,2,1,1), 'wide': (1,0,0,2,4095,4095),
    **{f'd{d}': (0,d,d,d,None,None) for d in (1,3,10)}
}
required = {(case,mode) for case in expected for mode in 'ABCD'}
required.update((case,'Interactive') for case in ('none','one','batch','reject','all32'))
for row in counts:
    required.remove((row['case'],row['mode']))
    values = list(expected[row['case']])
    if row['mode']=='Interactive':
        values[1] += 1
        values[2] += 2
    if [int(v) if v else None for v in list(row.values())[2:]] != values:
        raise ValueError(row)
if required:
    raise ValueError(required)
