"""Run from the scratch directory containing all candidate builds."""
import shutil, subprocess as sp
from pathlib import Path
src = Path(__file__).parent
probe = Path("R0/numeric")
probe.mkdir(exist_ok=True)
shutil.copy(src/"Program.cs",probe)
shutil.copy(src.parent/"perf/Measure.csproj",probe)
sp.run(["dotnet","build","-c","Release","-m:1"],cwd=probe,check=True)
for key in "R0 A0 B0 C0 X0 P0 R3 A3 B3 C3 X3 P3".split():
    work = Path(key)/"checks/bin/Release/net8.0"
    shutil.copy(probe/"bin/Release/net8.0/Measure.dll",work/"Numeric.dll")
    sp.run(["dotnet","exec","--depsfile","Tests.deps.json","--runtimeconfig","Tests.runtimeconfig.json",
            "Numeric.dll","trace.bin"],cwd=work,check=True)
    trace = (work/"trace.bin").read_bytes()
    assert len(trace) == 13*8192*64
    if key=="R0": baseline=trace
    diffs = sum(trace[i:i+64] != baseline[i:i+64] for i in range(0,len(trace),64))
    print(key,len(trace)//64,diffs)
