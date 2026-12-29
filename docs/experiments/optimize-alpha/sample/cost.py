"""Cold cumulative cost. Run from the kit or repository with a local packages/ folder."""
from pathlib import Path
import csv
import os
import shutil
import statistics
import subprocess
import tempfile

here = Path(__file__).resolve().parent
with tempfile.TemporaryDirectory(prefix="optimize-cost-") as tmp:
    work = Path(tmp)
    env = dict(os.environ, NUGET_PACKAGES=str(work / "cache"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    for key in ("IMMUTIVE_OPTIMIZE_MODE", "IMMUTIVE_OPTIMIZE_REPORT"):
        env.pop(key, None)
    shutil.copytree(here, work/"sample", ignore=shutil.ignore_patterns("bin", "obj"))
    shutil.copytree(here.parent/"packages", work/"packages")
    modes = ("off", "auto")
    for mode in modes:
        subprocess.run(["dotnet", "build", "sample", "-c", "Release", "-t:Rebuild", "-o", mode,
                        "-p:NuGetAudit=false", "-p:ImmutiveOptimize="+mode], cwd=work, env=env, check=True)
    samples = {}
    for i in range(7):
        for mode in modes[::1 if i%2 == 0 else -1]:
            data = subprocess.check_output(["dotnet", mode+"/Demo.dll", "--cost"], cwd=work, env=env, text=True)
            for row in csv.DictReader(data.splitlines()):
                samples.setdefault((int(row["calls"]), mode), []).append((float(row["us"]), int(row["allocated_bytes"])))
    print("calls,mode,median_us,median_bytes,samples_us")
    for (count, mode), pairs in samples.items():
        assert len(pairs)==7
        us, allocated = zip(*pairs)
        print(count, mode, statistics.median(us), statistics.median(allocated), " ".join(map(str, us)), sep=",")
