"""Check counterbalanced measurements and report medians, paired ratios and ranges."""
import csv
from statistics import median
import sys

with open(sys.argv[1], newline='') as src:
    rows = list(csv.DictReader(src))
assert len(rows) == 118
print("scenario,variant,rounds,usMedian,usMin,usMax,bytesMedian,bytesMin,bytesMax,ratioMedian,ratioMin,ratioMax,faster")
for scenario in ('diagnostics-1', 'diagnostics-100', 'forecast'):
    names = ['Current', 'Real', 'Manual'] if scenario == 'forecast' else ['Current', 'Integer', 'Real', 'Both', 'Manual']
    trial = [r for r in rows if r['scenario'] == scenario]
    n = len(names)
    assert len(trial) == 2 * n * n
    for i, r in enumerate(trial):
        assert (int(r['round']), int(r['order'])) == divmod(i, n)
        assert r['variant'] == names[(i // n + i % n) % n]
        assert int(r['runs']) == (4 if scenario == 'forecast' else 2)
    for name in names:
        sample = [r for r in trial if r['variant'] == name]
        us = [float(r['us']) for r in sample]
        size = [int(float(r['bytes'])) for r in sample]
        assert min(us) > 0 and min(size) > 0
        if name == 'Current':
            baseline = us
        ratios = [x / b for x, b in zip(us, baseline, strict=True)]
        print(scenario, name, len(sample), f'{median(us):.3f}', min(us), max(us),
              median(size), min(size), max(size), f'{median(ratios):.3f}', f'{min(ratios):.3f}',
              f'{max(ratios):.3f}', sum(r < 1 for r in ratios), sep=',')
