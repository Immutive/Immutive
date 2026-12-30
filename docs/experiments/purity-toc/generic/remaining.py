"""Find the narrowest declaration constraints without predicting verification."""
from collections import Counter
from pathlib import Path
import json
import sys
def kinds(row):
    return tuple(sorted({b.partition(':')[0] for b in row['Blockers'] or []}))
rows=json.loads(Path(sys.argv[1]).read_bytes())['Methods']
generic=[r for r in rows if 'generic-method' in r['Features'] and r['Diagnostic']=='PURE003']
primary=[r for r in generic if (r['SignatureDetail'] or r['Reason'])=='generic method constraints or shape']
for name,group in [('unverified generic',generic),('generic first',primary)]:
    sizes=Counter(len(kinds(row)) for row in group)
    print(name,len(group),'at least two kinds',sum(n for size,n in sizes.items() if size>=2))
    print('kinds per method',sorted(sizes.items()))
    print('methods per kind',Counter(k for r in group for k in kinds(r)).most_common())
    print('combinations',Counter(map(kinds,group)).most_common())
for r in sorted(generic,key=lambda row:(row['File'],row['Line'],row['Column'])):
    if len(kinds(r))<=1:
        print(kinds(r),r['File'],r['Line'],r['Method'])
