"""Keep reproducible evidence only. Reject missing and different cases across modes."""
from build_cases import apps
from setup import here
from pathlib import Path
from collections import defaultdict
import csv,sys,shutil,subprocess
d=Path(sys.argv[1]).resolve()
out=Path(sys.argv[2]).resolve()
out.mkdir(exist_ok=True)
def lines(name):
    return [s for s in (d/name).read_text().splitlines() if s.startswith(('case ','run ','count ','PASS ','Passed ','Application operations passed')) and not s.startswith('count setup ')]
orig=[s for s in lines('original.log') if s.startswith(('PASS ','Passed '))]
raw=lines('normal.log')
oracle={name:result for _,name,result in (s.split() for s in raw if s.startswith('case '))}
assert len(oracle)==22 and len(orig)==5
def compare(rows):
    assert [s for s in rows if s.startswith('case ')]==['case '+name+' '+answer for name,answer in oracle.items()]
    assert rows.count('Application operations passed')==3
compare(raw)
prior=lines('prior.log')
compare(prior)
findings=defaultdict(int)
data=orig+raw+prior
for mode in ['narrow','wide']:
    audits=[]
    for app in apps:
        path=f'{app}.{mode}.log'
        audit=lines(path)
        checks=[s for s in audit if s.startswith(('PASS ','Passed '))]
        audits+=checks
        data+=audit
        for kind in ['trace','speed','suite']:
            assert any(s.startswith(f'run {app} {mode} {kind} ') for s in audit)
        assert audit.count('Application operations passed')==2
        cases=[s for s in audit if s.startswith('case ')]
        assert cases==[s for s in raw if s.startswith('case '+app+'-')]*2
        for line in audit:
            if line.startswith('count '):
                _,case,key,n=line.split()
                if case=='suite':case=app+'-suite'
                else: assert case in oracle
                findings[mode,case,key]+=int(n)
    assert audits==orig
(out/'operations.txt').write_text('\n'.join(data)+'\n')
with (out/'counts.csv').open('w') as f:
    writer=csv.writer(f,lineterminator='\n')
    writer.writerow(['mode','operation','counter','n'])
    for key,n in sorted(findings.items()):
        writer.writerow([*key,n])
for app in apps: shutil.copyfile(d/(app+'.json'),out/(app+'.json'))
shutil.copyfile(d/'lab.log',out/'workflowlab.txt')
assert (d/'lab.log').read_bytes()==(d/'prev/Lab/results.txt').read_bytes()
from setup import source
subprocess.run([sys.executable,'-B',d/'prev/integrity.py',source,d/'original',d/'proof',d/'trial'],check=True)
print('Both adapters matched original assertions and all',len(oracle),'driver answers, including previous version')
