"""Build once per key, then run separate serial processes in rotating order."""
from pathlib import Path
import os, shutil, subprocess as sp, sys
os.environ.update(DOTNET_PROCESSOR_COUNT='2')
keys = sys.argv[1:]
for key in keys:
    if "MEASURE_REUSE" in os.environ: continue
    out = Path(key)/"perf"
    out.mkdir(exist_ok=True)
    for f in ("Measure.csproj", "Program.cs"):
        shutil.copy(Path(__file__).with_name(f), out)
    opts = []
    if key[1] == "3": opts += ["-p:Final=true"]
    if key[0] in "CP": opts += ["-p:UseVC=true"]
    for var in ("STUDY_FEED","STUDY_CACHE"):
        if var in os.environ: opts += ["--source",os.environ[var]]
    sp.run(["dotnet","build","-c","Release","-m:1",*opts], cwd=out, check=True, stdout=sys.stderr)
    if key[0] == "P":
        lib = "Immutive.ValueCollections.dll"
        shutil.copy(Path(key)/"checks/bin/Release/net8.0"/lib, out/"bin/Release/net8.0"/lib)
os.environ["DOTNET_TieredCompilation"] = '0'
if "MEASURE_BUILD_ONLY" in os.environ: sys.exit(0)
print("arm,round,width,operation,n,ns_op,B_op,retained_B", flush=True)
for run in range(4):
    j = run % len(keys)
    for key in keys[j:]+keys[:j]:
        sp.run(["dotnet","perf/bin/Release/net8.0/Measure.dll",key,str(run+1)],cwd=key,check=True)
