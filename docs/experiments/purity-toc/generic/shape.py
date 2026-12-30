"""Count surface forms in the previously verified method population. No attempted semantic proof."""
import collections
import json
from pathlib import Path
import sys


def parameters(method):
    head, _, rest = method.partition('(')
    assert head and rest.endswith(')') and not head.endswith(' ')
    values = rest[:-1]
    depth = start = 0
    for i, c in enumerate(values):
        if c in '<[(':
            depth += 1
        elif c in '>])':
            depth -= 1
            if depth < 0:
                raise ValueError(method)
        elif c == ',' and depth == 0:
            yield values[start:i].strip()
            start = i + 1
    if depth:
        raise ValueError(method)
    if values:
        yield values[start:].strip()


data = json.loads(Path(sys.argv[1]).read_bytes())
rows = [m for m in data['Methods'] if 'generic-method' in m['Features']]
func = []
flags = []
for m in rows:
    types = list(parameters(m['Method']))
    if any(t.startswith('System.Func<') for t in types):
        func.append(m)
        if 'bool' in types:
            flags.append(m)
print('Analyzer', data['Analyzer'])
for name, methods in [('generic methods',rows),('direct Func',func),('direct Func and bool',flags)]:
    print(name,len(methods), sorted(collections.Counter(m['Diagnostic'] for m in methods).items()))
    print('  generic owner',sum('generic-owner' in m['Features'] for m in methods))
    print('  first reasons',sorted(collections.Counter(m['SignatureDetail'] or m['Reason'] or 'clean' for m in methods).items()))
for m in flags:
    print(m['File'], m['Line'], m['Method'].partition('(')[0], m['Blockers'])
