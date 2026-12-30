import json
from pathlib import Path
def load(key):
    return [json.loads(x) for x in (Path("obj")/key/"cases.jsonl").read_text().splitlines()]
old,new=load("before"),load("after")
if len(old)!=900 or len(old)!=len(new): raise ValueError("Incomplete")
print('culture,cases,wrong_before,wrong_after,old_wrong_id,new_wrong_id,old_wrong_groups,new_wrong_groups,changed_hit,hidden_by_hit,hidden_by_count')
for env in dict.fromkeys(x['env'] for x in old):
    pairs=[(a,b) for a,b in zip(old,new,strict=True) if a['env']==env and 'ok' in a]
    if not all(all(a[k]==b[k] for k in ('env','text','held','mode','expected')) for a,b in pairs): raise ValueError("Different inputs")
    a,b=zip(*pairs)
    print(env,len(a),*(sum(not x['ok'] for x in rows) for rows in (a,b)),
        *(sum(x['expected']!=x['id'] for x in rows) for rows in (a,b)),
        *(sum(not x['groups'] for x in rows) for rows in (a,b)),
        sum((u['id']!=0)!=(v['id']!=0) for u,v in pairs),
        sum(u['id']!=v['id'] and bool(u['id'])==bool(v['id']) for u,v in pairs),
        sum(u['id']!=v['id'] and u['count']==v['count'] for u,v in pairs),sep=',')
for a,b in zip(old,new):
    if a.get('control') and a!=b: print('control',a['env'],a['text'],a['first'],b['first'])
if not all(x.get('ok',True) for x in new): raise ValueError('Unexpected new result')
