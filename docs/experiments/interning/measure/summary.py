"""Print batch medians and nearest-rank p95 from the raw observations."""
from collections import defaultdict
import csv
from math import ceil
from pathlib import Path
from statistics import median
import sys


def groups(name, keys):
    index = defaultdict(list)
    with (Path(__file__).parent / 'results' / (name + '.csv')).open() as f:
        for row in csv.DictReader(f):
            index[tuple(row[k] for k in keys.split())].append(row)
    return index


def show(name, keys, columns):
    print(keys, 'runs', *[x + '_median' for x in columns.split()], columns.split()[0] + '_p95')
    for label, rows in groups(name, keys).items():
        values = [sorted(float(row[k]) for row in rows) for k in columns.split()]
        print(*label, len(rows), *(f'{median(v):.2f}' for v in values),
              values[0][ceil(len(rows)*.95)-1])


for table in sys.argv[1:] or ['time','heap','edits','integration','build']:
    if table == 'build':
        show(table, 'generator', 'total_ms driver_ms allocated_bytes source_utf8 dll_bytes il_bytes')
    elif table == 'integration':
        show(table, 'unique mode', 'ns_per_item bytes_per_item parents children wire_bytes')
    elif table == 'edits':
        show(table, 'change_percent queries method', 'ns_per_op bytes_per_op equal')
    elif table in ('heap', 'initial-heap', 'time'):
        show(table, 'n dup length threads depth arity groups reuse method',
             'ns_per_op bytes_per_op nodes contentions' if table == 'time' else 'heap_bytes nodes')
    else:
        raise ValueError(table)
