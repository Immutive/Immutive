"""Exploratory check after the planned comparisons, no changes to submissions."""
import csv, os, shutil, statistics, subprocess as sp, sys
from pathlib import Path
root = Path(__file__).parent
# Do not silently measure an earlier candidate from another scratch directory.
if Path("Q3/checks/bin/Release/net8.0/Immutive.ValueCollections.dll").read_bytes() != Path(sys.argv[1]).read_bytes():
    raise SystemExit("Q3 and the specified final product DLL differ")
host = Path("R3/cadence")
host.mkdir(exist_ok=True)
shutil.copy(root/"Program.cs",host)
shutil.copy(root.parent/"perf/Measure.csproj",host)
sp.run(["dotnet","build","-c","Release","-m:1"],cwd=host,check=True)
keys = ["R3","A3","B3","C3","X3","Q3"]
os.environ.update(DOTNET_TieredCompilation='0', DOTNET_PROCESSOR_COUNT='2')
with open('cadence.csv','w') as out:
    out.write("arm,round,width,every,ns_update,bytes_update,sum\n")
    out.flush()
    for i in range(len(keys)):
        for key in keys[i:]+keys[:i]:
            path = Path(key)/"checks/bin/Release/net8.0"
            shutil.copy(host/"bin/Release/net8.0/Measure.dll",path/"Cadence.dll")
            sp.run(["dotnet","exec","--depsfile","Tests.deps.json","--runtimeconfig",
                    "Tests.runtimeconfig.json","Cadence.dll",key,str(i+1)],cwd=path,check=True,stdout=out)
with open("cadence.csv") as f:
    rows = list(csv.DictReader(f))
assert len(rows)==360
with open("cadence-medians.csv","w") as f:
    out=csv.writer(f,lineterminator="\n")
    out.writerow(["width","every","arm","ns_update","bytes_update"])
    for w in ('16','512'):
        assert len(set(r['sum'] for r in rows if r['width']==w))==1
        for n in ('0','64','32','8','1'):
            for k in keys:
                subset=[r for r in rows if (r['width'],r['every'],r['arm'])==(w,n,k)]
                assert len(subset)==6
                out.writerow([w,n,k,*[round(statistics.median(float(r[j]) for r in subset),3)
                                        for j in ("ns_update","bytes_update")]])
