"""Compare the same two modules again on a different immutable checkout."""
import json
from collections import Counter
from pathlib import Path
import sys

def load(folder):
    base, target=[json.loads((folder/f).read_bytes()) for f in ['baseline-census.json','census.json']]
    assert base['SourceTextSha256']==target['SourceTextSha256']
    key=lambda m:tuple(m[k] for k in ('Project','File','Method','Result'))
    old=[key(m) for m in base['Methods']]
    assert old==[key(m) for m in target['Methods']]
    def views(report):
        return dict(methods=report['Total'],diagnostics=Counter(m['Diagnostic'] for m in report['Methods']),
                    generic=Counter(m['Diagnostic'] for m in report['Methods'] if 'generic-method' in m['Features']),
                    multiple=report['MultipleBlockers'],version=report['Analyzer'])
    summary=dict(rc1=views(base),rc2=views(target),
        changed=[dict(method=a['Method'],file=a['File'],line=a['Line'],rc1=a['Diagnostic'],rc2=b['Diagnostic'])
        for a,b in zip(base['Methods'],target['Methods']) if a['Diagnostic']!=b['Diagnostic']])
    return old,target,summary

a,b,original=load(Path(sys.argv[1]))
c,d,new=load(Path(sys.argv[2]))
for v in ['rc1','rc2']:
    assert original[v]['version']==new[v]['version']
def changed(x,y):
    return [k for k in x if x[k]!=y.get(k)]
sources=b['SourceTextSha256']
current=d['SourceTextSha256']
print(json.dumps(dict(original=original,other=new,changed_sources=sorted(set(changed(sources,current)+changed(current,sources))),
        signatures_removed=list((Counter(a)-Counter(c)).elements()),signatures_added=list((Counter(c)-Counter(a)).elements())),
        ensure_ascii=False,indent=2))
