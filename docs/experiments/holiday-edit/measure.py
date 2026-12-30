"""Build one timing driver per public surface, keep initial, control and revised runs separate."""
import csv, os, statistics, subprocess as sp, sys, shutil, hashlib
from pathlib import Path
lab=Path(__file__).resolve().parent
dll='Immutive.ValueCollections.dll'
def folder(key):
    return Path('out')/key/'checks/bin/Release/net10.0'
def prep():
    for stage in ('0','3'):
        p=Path('bench'+stage)
        p.mkdir()
        shutil.copy(lab/'Bench.cs',p)
        (p/'Bench.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<NuGetAudit>false</NuGetAudit><ImplicitUsings>enable</ImplicitUsings><UseSharedCompilation>false</UseSharedCompilation>
<DefineConstants>S{stage}</DefineConstants></PropertyGroup>
<ItemGroup><Reference Include="Quartz"><HintPath>../{folder('C'+stage)}/Quartz.dll</HintPath></Reference></ItemGroup>
</Project>""")
        sp.run(['dotnet','build',str(p),'-c','Release','-m:1'],check=True)
def replace(key):
    original=Path('out')/('C'+key[1])
    out=Path('out')/key
    new=Path('improved/lib/net10.0')/dll
    assert new.read_bytes()!=(folder('C'+key[1])/dll).read_bytes()
    for source in (original/'run',folder('C'+key[1])):
        destination=out/source.relative_to(original)
        shutil.copytree(source,destination)
        shutil.copy(new,destination)
        assert (destination/dll).read_bytes()==new.read_bytes()
    with (out/'checks.txt').open('w') as f:
        sp.run(['dotnet','Run.dll'],cwd=folder(key),stdout=f,check=True)
def measure(name,keys):
    os.environ.update(DOTNET_TieredCompilation='0',DOTNET_PROCESSOR_COUNT='2')
    with open(name+'.csv','x') as out:
        print('arm,round,operation,n,ns_op,B_op,retained_B,limit_ns',file=out,flush=True)
        for i in range(4):
            for key in keys[i%len(keys):]+keys[:i%len(keys)]:
                d=folder(key)
                if key[0] in 'CP':
                    version='before' if key[0]=='C' else 'after'
                    assert (d/dll).read_bytes()==(Path(version)/dll).read_bytes()
                assert (d/'Quartz.dll').read_bytes()==(Path('out')/key/'run/Quartz.dll').read_bytes()
                shutil.copy(Path('bench'+key[1])/'bin/Release/net10.0/Bench.dll',d)
                sp.run(['dotnet','exec','--runtimeconfig','Run.runtimeconfig.json','--depsfile','Run.deps.json','Bench.dll',key,str(i+1)],cwd=d,stdout=out,check=True)
    with open(name+'.csv') as f: rows=list(csv.DictReader(f))
    with open(name+'-medians.csv','x') as out:
        w=csv.writer(out,lineterminator='\n')
        w.writerow(['arm','operation','ns_op','B_op','retained_B','limit_ns'])
        for key in keys:
            for op in dict.fromkeys(r['operation'] for r in rows):
                g=[r for r in rows if r['arm']==key and r['operation']==op]
                assert len(g)==4
                w.writerow([key,op]+[round(statistics.median(float(r[c]) for r in g),3) if g[0][c] else '' for c in ('ns_op','B_op','retained_B','limit_ns')])
if sys.argv[1]=='prepare':prep()
elif sys.argv[1]=='replace':
    for key in sys.argv[2:]:replace(key)
else:measure(sys.argv[1],sys.argv[2:])

