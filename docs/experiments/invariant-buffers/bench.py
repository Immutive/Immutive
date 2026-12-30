"""Run the packaged order example from two isolated local feeds in both orders."""
import os
from pathlib import Path
import subprocess
import sys

if len(sys.argv) != 3:
    raise ValueError("expected baseline and candidate roots")
modes = dict(zip(("baseline", "candidate"), map(Path, sys.argv[1:])))
results = {}
print("order,mode,case,checksum,iterations,median_ns,low_ns,high_ns,allocated_bytes")
for first, second in (("baseline", "candidate"), ("candidate", "baseline")):
    for name in [first, second]:
        app = modes[name] / "Orders/bin/Release/net10.0/Orders.dll"
        run = subprocess.run(["dotnet", app, "--measure"], env=dict(os.environ, DOTNET_TieredCompilation="0"),
                             check=True, stdout=subprocess.PIPE, text=True)
        seen = set()
        for line in run.stdout.splitlines():
            if not line.startswith("case "):
                continue
            _, case, check, n, median, low, high, size = line.split()
            if case in seen or results.setdefault(case, (check, n)) != (check, n):
                raise ValueError("different inputs or outputs")
            seen.add(case)
            print(first, name, case, check, n, median, low, high, size, sep=",", flush=True)
        assert len(seen) == len(results) == 11
