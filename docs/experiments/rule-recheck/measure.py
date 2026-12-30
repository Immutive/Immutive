"""Run the two actual builds alternately on a quiet core. Exclude compilation from measurements."""
from build import APPS
from pathlib import Path
import os
import subprocess
import sys

root=Path(sys.argv[1]).resolve()
versions=sys.argv[2:]
checks={}
print("order,mode,operation,result,n,median_us,min_us,max_us,allocated_bytes")
for order in [versions,versions[::-1]]:
    for app,(path, project, _) in APPS.items():
        for label in order:
            cwd = root / label / "examples" / path
            dll=cwd / f"bin/Release/net10.0/{project}.dll"
            run=subprocess.run(["dotnet",dll,"--measure"],cwd=cwd,check=True,stdout=subprocess.PIPE,text=True,
                env=dict(os.environ,DOTNET_TieredCompilation="0"))
            seen=set()
            for line in run.stdout.splitlines():
                if not line.startswith("timing "): continue
                _,key,value,count,mid,low,high,size=line.split()
                if key in seen or checks.setdefault(key,(value,count)) != (value,count):
                    raise ValueError("Unexpected results for " + key)
                seen.add(key)
                print(order[0],label,key,value,count,mid,low,high,size,sep=",",flush=True)
            if len(seen)!=(4 if app=="factory" else 5): raise ValueError("Wrong driver: "+project)
