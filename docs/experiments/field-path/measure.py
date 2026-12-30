"""Use the unmodified original drivers of #542. Vary only the uninstrumented Editing binary."""
import argparse
import csv
from itertools import permutations
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

parser = argparse.ArgumentParser()
parser.add_argument("original", type=Path, help="bin/original from the #542 harness")
parser.add_argument("checkpoint", type=Path, help="Editing.dll at 05460661")
parser.add_argument("reuse", type=Path, help="Editing.dll at 6b6615f3")
parser.add_argument("--tiered", action="store_true", help="Use the default .NET tiered compilation")
args = parser.parse_args()
if len(os.sched_getaffinity(0)) != 1:
    raise ValueError("Pin one available CPU using taskset -c")
dll = "Immutive.StructuralView.Editing.dll"
apps = {"factory": ("FactorySimulator.Checks", 6), "configuration": ("ConfigurationEditor", 9),
        "business": ("BusinessDataManagement", 7)}
writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow("round,position,mode,operation,result,n,median_us,min_us,max_us,allocated_bytes".split(","))
expected = {}
with tempfile.TemporaryDirectory() as directory:
    work = Path(directory)
    for mode, source in [("original", None), ("checkpoint", args.checkpoint), ("reuse", args.reuse)]:
        shutil.copytree(args.original, work/mode)
        if source:
            for app in apps:
                shutil.copyfile(source, work/mode/app/dll)
    for trial, order in enumerate(permutations(("original","checkpoint","reuse"))):
        for app, (assembly, cases) in apps.items():
            for position, mode in enumerate(order):
                run = subprocess.run(["dotnet", assembly+".dll", "--measure"], cwd=work/mode/app,
                    capture_output=True, text=True, env=dict(os.environ, DOTNET_TieredCompilation="1" if args.tiered else "0"))
                if run.returncode or "Application operations passed" not in run.stdout or "count " in run.stdout:
                    raise ValueError(run.stdout + run.stderr)
                seen = set()
                for row in run.stdout.splitlines():
                    if not row.startswith("timing "):
                        continue
                    _, name, result, n, t, low, high, allocated = row.split()
                    if name in seen or expected.setdefault(name,(n,result)) != (n,result):
                        raise ValueError(row)
                    if not float(low) <= float(t) <= float(high):
                        raise ValueError(row)
                    seen.add(name)
                    writer.writerow([trial,position,mode,name,result,n,t,low,high,allocated])
                if len(seen) != cases:
                    raise ValueError((app, seen))
                sys.stdout.flush()
        print("completed", trial+1, file=sys.stderr, flush=True)
    if len(expected) != 22:
        raise ValueError(expected)
