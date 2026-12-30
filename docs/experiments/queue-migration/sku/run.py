"""Replay exactly the two catalog sources, with the existing order validation project."""
from pathlib import Path
import subprocess as sp, json,os,time,collections
os.chdir(Path(__file__).resolve().parent)
def read(ref, name):
    return sp.check_output(["git","show",ref+":"+name], text=True)
template=read("22210803b7b7c103173d77ddd83caa9c3b45c47aa55d97b25f4f7290d4841d43",
    "docs/experiments/business-composition/Composition.csproj")
root=Path("obj")
for version,ref in [('before','c708e0e6abc4820ae434fae2c8305ed5c0670f538edac3cfe6b9925513ba56f5'),('after','d4905b6799ddfc8a45ac456146d184fd714c12f37f71918b3a689e269854dd82')]:
    tmp=root/version
    tmp.mkdir(parents=True,exist_ok=True)
    project=tmp/'Probe.csproj'
    project.write_text(template.replace('../../../','../../../../../../')
        .replace('$(Orders)/Catalog.cs;', '').replace('obj/prior/*.cs','../../Search.cs'))
    (tmp/'Catalog.cs').write_text(read(ref,'examples/BusinessDataManagement/Catalog.cs'))
    start=time.monotonic()
    sp.run(['dotnet','build',project,'-c','Release','-m:1','-p:EnableSourceControlManagerQueries=false',
            '-p:NuGetAudit=false','-v:q'],check=True)
    built=time.monotonic()
    with (tmp/'cases.jsonl').open('w') as out:
        sp.run(['dotnet',tmp/'bin/Release/net10.0/Probe.dll'],stdout=out,check=True)
    print(version,'build',round(built-start,3),'run',round(time.monotonic()-built,3))
