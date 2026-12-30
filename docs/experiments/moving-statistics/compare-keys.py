"""Medians over two fresh processes, four measured rounds in each."""
from pathlib import Path
import csv, itertools, statistics
folder = Path(__file__).parent/'results'
for family in ['text','equality']:
    for version in ['original','candidate']:
        keys = ['mode','operation'] if family=='text' else ['width','method','operation']
        tag = '-v3' if family=='text' else ''
        names = [f'{family}-{version}{tag}-{i}.csv' for i in [1,2]]
        rows = [r for name in names for r in csv.DictReader((folder/name).open())]
        for label, group in itertools.groupby(sorted(rows,key=lambda r: tuple(r[k] for k in keys)),key=lambda r: tuple(r[k] for k in keys)):
            values=list(group)
            assert len(values)==8
            print(family,version,*label,round(statistics.median(float(r['ns_op']) for r in values),2),values[0].get('bytes_op',values[0].get('B_op')))
