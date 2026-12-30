"""Use dotnet exec with the same depsfile that was used for the acceptance suite."""
from pathlib import Path
import sys, os, subprocess as sp, shutil
os.environ.update(DOTNET_TieredCompilation="0", DOTNET_PROCESSOR_COUNT="2")
keys = sys.argv[2:]
def launch(key,*args):
    path = Path(key)/"checks/bin/Release/net8.0"
    shutil.copy(Path("R3/perf/bin/Release/net8.0/Measure.dll"), path)
    sp.run(["dotnet", "exec", "--depsfile", "Tests.deps.json", "--runtimeconfig",
            "Tests.runtimeconfig.json", "Measure.dll", *args], cwd=path,check=True)

if sys.argv[1]=="extra":
    for key in keys:
        print("Version",key,flush=True)
        launch(key,"extra")
else:
    print("arm,round,width,operation,n,ns_op,B_op,retained_B",flush=True)
    for run in range(4):
        j = run % len(keys)
        for key in keys[j:]+keys[:j]:
            launch(key,key,str(run+1))
