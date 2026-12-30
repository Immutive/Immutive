"""Reject counter or failure mismatches across the three strategies. No performance timing here."""
import collections
import csv
from pathlib import Path
import sys
from build import APPS

def audit(label, filename):
    data = {}
    processed = collections.Counter()
    for line in Path(filename).read_text().splitlines():
        if line.startswith("run "):
            _,app,mode=line.split()
            processed[app,mode]+=1
        if not line.startswith("audit "): continue
        _,name,rule,*metrics=line.split()
        if name=="setup": continue
        key=app,name,rule
        rows=data.setdefault(key,{})
        if mode in rows: raise ValueError(key)
        requested, skipped, failed, scoped, blocked=map(int,metrics)
        if not (0<=skipped<=requested and 0<=failed<=requested and 0<=blocked<=scoped<=requested):
            raise ValueError(line)
        if mode=="full" and skipped!=0: raise ValueError(line)
        if mode=="session" and skipped>scoped-blocked: raise ValueError(line)
        rows[mode]=(requested, failed, scoped, blocked, skipped)
    if len(processed)!=9 or any(x!=1 for x in processed.values()): raise ValueError(processed)
    for (app,name,rule), row in data.items():
        if len(row)!=3 or len(set(v[:4] for v in row.values()))!=1: raise ValueError(row)
        yield (label,app,name,rule,"range" if int(rule.split(".")[-1])<3 else "custom",
               *row["full"][:4],row["session"][-1],row["exact"][-1])

rows=[*audit("checks",sys.argv[1]),*audit("edits",sys.argv[2])]
groups=collections.defaultdict(lambda:[0]*7)
for source,app,name,rule,kind,requests,failures,scoped,blocked,session,exact in rows:
    totals=groups[source,app]
    for i,n in enumerate([requests,session,exact,requests if kind=="custom" else 0,exact if kind=="custom" else 0,scoped,blocked]):
        totals[i]+=n
if len(groups)!=6 or len(set(r[2] for r in rows if r[0]=="edits"))!=14: raise ValueError("Missing case")
for (source,app),result in groups.items(): print(source,app,*result,file=sys.stderr)
writer=csv.writer(sys.stdout,lineterminator="\n")
writer.writerow("suite,app,case,rule,kind,requested,failed,scoped,blocked,session_skipped,exact_skipped".split(","))
writer.writerows(rows)
