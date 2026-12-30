from pathlib import Path
import subprocess
import os
import shutil
import sys
here=Path(__file__).resolve().parent
root,out=map(lambda arg: Path(arg).resolve(),sys.argv[1:3])
mode=sys.argv[3]
if mode not in ["original","trace","exact","adaptive"]: raise ValueError(mode)
if not (root/".trial-536").exists(): raise ValueError(root)
shutil.copytree(here/"Controls",out/"Controls",ignore=shutil.ignore_patterns("bin","obj"))
(out / "Apps").mkdir()
shutil.copyfile(here/"Apps/Measure.cs",out/"Apps/Measure.cs")
flags="TRIAL_"+mode.upper()
if mode!="original": flags+="%3BEXPERIMENT"
subprocess.run(["dotnet","build","Controls","-m:1","-c","Release","-v:q", "-p:UseSharedCompilation=false",
                "-p:Root="+str(root),"-p:Flags="+flags],cwd=out,check=True)
for f in sorted((out/"Controls/obj/Release/net10.0/generated").rglob("*.Factory.g.cs")):
    print(f.name,f.stat().st_size)
    print(*[x.strip() for x in f.read_text().splitlines() if x.startswith("// proof")],sep="\n")
dll=out/"Controls/bin/Release/net10.0/Controls.dll"
subprocess.run(["dotnet",dll],cwd=out,check=True,
               env=dict(os.environ, RECHECK="exact",DOTNET_TieredCompilation="0"))
