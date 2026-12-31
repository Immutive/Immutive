"""Sequential Linux/glibc measurements with per-process peaks for two conditions."""
import os
from pathlib import Path
import subprocess
import sys

if len(sys.argv) != 2:
    sys.exit("usage: python3 run.py NEW_DIRECTORY")
folder = Path(sys.argv[1]).resolve()
folder.mkdir(parents=True)
env = dict(os.environ, DOTNET_TieredCompilation="0")
for version in (10, 11):
    command = ["dotnet", Path(__file__).resolve().parent / f"bin/Release/net{version}.0/Bench.dll"]
    for kind in ("time", "heap"):
        with (folder / f"{kind}-{version}.csv").open("wb") as output:
            subprocess.run(command + [kind], env=env, stdout=output, check=True)
    with (folder / f"process-{version}.csv").open("wb") as output:
        output.write(b"runtime,test,arm,trial,startHandles,endHandles,startNative,endNative,"
                     b"startCommitted,endCommitted,startRss,endRss,startPeak,endPeak\n")
        output.flush()
        for test in ("priceFar", "planFew"):
            arms = ["Off", "Locked", "Strong", "Weak"]
            for trial in range(3):
                for arm in arms if trial % 2 == 0 else reversed(arms):
                    subprocess.run(command + ["process", test, arm, str(trial)],
                                   env=env, stdout=output, check=True)
