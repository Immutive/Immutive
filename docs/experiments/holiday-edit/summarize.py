"""Check the integrated results and produce local aggregate CSVs. No upstream test text is exported."""
import csv
import statistics
import xml.etree.ElementTree as ET
from pathlib import Path

def save(name, header, rows):
    with Path(name).open('x') as f:
        writer = csv.writer(f, lineterminator='\n')
        writer.writerow(header.split(','))
        writer.writerows(rows)

def checks(root, key):
    lines = (Path(root)/key/'checks.txt').read_text().splitlines()
    assert all(line.startswith(('PASS ', 'FAIL ')) for line in lines), key
    names = [line.split()[1] for line in lines]
    assert len(set(names)) == len(lines) == [4, 16, 32, 49][int(key[1])], key
    return names, [s.split()[1] for s in lines if s.startswith('FAIL ')]

original = ET.parse('selected/TestResults/base.trx').findall('.//{*}UnitTestResult')
passed = sum(test.get('outcome') == 'Passed' for test in original)
assert len(original)==144 and passed>0 and all(test.get('outcome') in ('Passed','NotExecuted') for test in original)
if passed != 140:
    print('Baseline differs from the recorded 140 passes. Check time zone data and base.trx:', passed)
rows = []
for suffix, groups in [('0','RABC'), ('1','RABC'), ('2','RABC'), ('2r','RAB'), ('3','RABCX')]:
    for group in groups:
        key = group + suffix
        names, fails = checks('out', key)
        assert checks('early', key) == (names, fails), key
        assert fails == (['S2.snapshot'] if key in ['R2','A2','B2'] else []), key
        for variant in ([key, 'P'+suffix] if group == 'C' else [key]):
            assert checks('out', variant) == (names, fails)
            result = (Path('out')/variant/'upstream.csv').read_text().strip().split(',')
            assert result == [variant,'144',str(passed),str(144-passed),'True','0'], result
            rows.append([variant,len(names),len(names)-len(fails),' '.join(fails),*result[1:]])
names, fails = checks('early','Y3')
assert set(fails) == {'S0.live','S2.snapshot','S2.stale','S3.stale'}
rows.append(['Y3',len(names),len(names)-len(fails),' '.join(fails),*['']*5])
save('acceptance.csv','stage,independent,pass,failed_checks,upstream,up_pass,up_skipped,same_as_original,exit',rows)

with open('probes.csv') as f:
    probe = list(csv.DictReader(f))
rows = []
for kind in dict.fromkeys(r['kind'] for r in probe):
    for version in ['before','after']:
        group = [r for r in probe if r['kind']==kind and r['version']==version]
        assert sorted(r['round'] for r in group) == list('1234')
        values = [round(statistics.median(float(r[c]) for r in group),3) for c in ('ns_op','B_op')]
        rows.append([kind,version,*values])
save('probe-medians.csv','kind,version,ns_op,B_op',rows)

for stage in '03':
    for arm in 'RABC':
        with open('trial'+stage+'-medians.csv') as f:
            timed=[r for r in csv.DictReader(f) if r['arm']==arm+stage and r['limit_ns'] and float(r['limit_ns'])>0]
        assert len(timed)==(3 if stage=='0' else 6)
        print(arm+stage, 'over budget', [r['operation'] for r in timed if float(r['ns_op'])>float(r['limit_ns'])])
