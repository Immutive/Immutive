import csv
from pathlib import Path
from statistics import median
import sys

folder = Path(sys.argv[1]) if len(sys.argv) == 2 else Path(__file__).parent / 'data'
for v in ('10','11'):
    with (folder / f'timing-{v}.csv').open() as f:
        rows = list(csv.DictReader(f))
    assert len(rows) == 216 and all(r['runtime'].startswith(v+'.') for r in rows)
    for n in ('1024','65536'):
        for source in ('stepped','stored'):
            sample = [r for r in rows if r['n']==n and r['source']==source]
            assert len(sample) == 54 and len({r['checksum'] for r in sample}) == 1
            tests = {}
            for method in ('array','concrete','contract'):
                result = [r for r in sample if r['method']==method]
                assert sorted(int(r['round']) for r in result) == list(range(18))
                tests[method] = [float(r['ns']) for r in result]
            ratios = [x/y for x,y in zip(tests['contract'], tests['concrete'])]
            print(v,n,source, 'medians (ns)', *(f'{median(t):.2f}' for t in tests.values()),
                  'paired median, min, max', *(f'{f(ratios):.2f}' for f in (median,min,max)),
                  'max batch bytes',max(int(r['bytes']) for r in sample))
