import csv
from statistics import median

def read_csv(path):
    with open(path) as f:
        return list(csv.DictReader(f))

throughput = read_csv('throughput.csv')
phase = read_csv('phase.csv')
arms = ['baseline', 'standalone']
assert len(throughput)==32 and len(phase)==2048
for scenario in ['ascending', 'random', 'constant', 'periodic']:
    rows = [r for r in throughput if r['scenario']==scenario]
    assert len({tuple(r[k] for k in ['checksum','min','max','variance']) for r in rows})==1
    assert all(float(r['B_op'])==0 for r in rows)
    assert all(sorted(r['round'] for r in rows if r['arm']==a)==list('1234') for a in arms)
    print(scenario, *[round(median(float(r['ns_op']) for r in rows if r['arm']==a),3) for a in arms])
for key in ['first_ns','middle_ns']:
    for arm in arms:
        medians = []
        for i in '1234':
            cases = [r for r in phase if r['arm']==arm and r['round']==i]
            assert sorted(int(r['cycle']) for r in cases)==list(range(256))
            medians.append(median(float(r[key]) for r in cases))
        print(key, arm, median(medians), medians)
