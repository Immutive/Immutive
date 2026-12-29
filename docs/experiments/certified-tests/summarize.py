"""Medians of measured batch means, in ns per whole suite and B per run."""
import csv
from pathlib import Path
from statistics import median
import sys


def summarize(folder):
    rows = {}
    for i in range(1, 4):
        with (folder / f'time{i}.csv').open() as f:
            for row in csv.DictReader(f):
                key = row['example'], row['method']
                rows.setdefault(key, []).append((float(row['ns']), float(row['bytes'])))
    if len(rows) != 18 or any(len(values) != 21 for values in rows.values()):
        raise ValueError("incomplete benchmark")
    print('example,method,ns,bytes')
    for key, samples in rows.items():
        ns, allocated = map(median, zip(*samples))
        print(*key, f'{ns:.3f}', f'{allocated:.0f}', sep=',')


if __name__ == '__main__':
    summarize(Path(sys.argv[1] if len(sys.argv)>1 else 'evidence'))
