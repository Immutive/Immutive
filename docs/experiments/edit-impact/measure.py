"""Counterbalanced launches. No concurrent measurements, no tracing in the binaries."""
from build_cases import apps
from pathlib import Path
import subprocess,csv,sys,os
out=Path(sys.argv[1]).resolve()
if len(os.sched_getaffinity(0))!=1: raise ValueError('Pin a single CPU with taskset -c first')
modes=sys.argv[2:] or ['original','prior','narrow','wide']
if len(modes)!=4 or len(set(modes))!=4: raise ValueError(modes)
writer=csv.writer(sys.stdout,lineterminator='\n')
writer.writerow('round,position,mode,operation,result,n,median_us,min_us,max_us,allocated_bytes'.split(','))
expected={}
for rnd in range(4):
    # Each variant occupies each position once, ordered pairs balanced.
    for app,(_,_,project) in apps.items():
        if os.getenv("CONFIG_ONLY")=="1" and app!="configuration": continue
        for pos,idx in enumerate((0,1,3,2)):
            mode=modes[(idx+rnd)%4]
            root=out/'bin'/mode/app
            print(rnd,mode,app,file=sys.stderr,flush=True)
            run=subprocess.run(['dotnet',project+'.dll','--measure'],cwd=root,check=True,stdout=subprocess.PIPE,
                text=True,env=dict(os.environ,DOTNET_TieredCompilation=os.environ.get('TRIAL_TIERED','0')))
            assert 'Application operations passed' in run.stdout and 'count ' not in run.stdout
            seen=set()
            for s in run.stdout.splitlines():
                if not s.startswith('timing '): continue
                _,name,result,n,t,low,high,alloc=s.split()
                assert name not in seen and expected.setdefault(name,(n,result))==(n,result)
                assert float(low)<=float(t)<=float(high)
                seen.add(name)
                writer.writerow([rnd,pos,mode,name,result,n,t,low,high,alloc])
                sys.stdout.flush()
            assert len(seen)==dict(factory=6,configuration=9,business=7)[app]
assert len(expected)==(9 if os.getenv("CONFIG_ONLY")=="1" else 22)
