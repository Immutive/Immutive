"""Partition same-input results by original cause and measure secondary barriers."""
import collections
import json
import sys
from pathlib import Path

def read(filename):
    data = json.loads(Path(filename).read_bytes())
    rows = {(m['File'], m['Line'], m['Column'], m['Method'], m['Result'], m['Project']): m for m in data['Methods']}
    if len(rows) != data['Total'] or len(rows) != len(data['Methods']):
        raise ValueError('Duplicate or missing declaration')
    return data, rows

original, before = read(sys.argv[1])
candidate, after = read(sys.argv[2])
if (original['SourceTextSha256'] != candidate['SourceTextSha256'] or before.keys() != after.keys()
        or original['Roslyn'] != candidate['Roslyn'] or original['Runtime'] != candidate['Runtime']):
    raise ValueError('Use the same files, method set and compiler/runtime')

print('Roslyn', original['Roslyn'], 'runtime', original['Runtime'], 'methods', len(before))
for caption, rows in [('Before', before), ('After', after)]:
    print(caption, sorted(collections.Counter(m['Diagnostic'] for m in rows.values()).items()))
for cause in ('parameter', 'receiver is not a verified read-only input', 'type initialization may have effects'):
    methods = [k for k, m in before.items() if m['Diagnostic'] == 'PURE003'
               and (m['SignatureDetail'] or m['Reason']) == cause]
    print(cause, len(methods))
    print('  Outcomes', sorted(collections.Counter(after[k]['Diagnostic'] for k in methods).items()))
    reasons = collections.Counter(after[k]['SignatureDetail'] or after[k]['Reason'] for k in methods
                                  if after[k]['Diagnostic'] == 'PURE003')
    print('  Unresolved by reason', sorted(reasons.items()))
for key in sorted(after):
    old, new = before[key]['Diagnostic'], after[key]['Diagnostic']
    if old != new:
        print(f'{old} -> {new} {key[5]} {key[0]}:{key[1]} {key[3]}')
