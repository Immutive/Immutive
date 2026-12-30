"""Measure two trusted local analyzer DLLs in fresh, alternately ordered processes."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time

base, candidate, output = map(Path, sys.argv[1:])
source = Path(__file__).resolve().parent
inputs = [base.resolve(), candidate.resolve()]
env = dict(os.environ, DOTNET_PROCESSOR_COUNT="1", DOTNET_TieredCompilation="0")
runs = []
with tempfile.TemporaryDirectory() as tmp:
    for name in ["Probe.csproj", "Program.cs", "global.json"]:
        shutil.copy(source / name, tmp)
    subprocess.run(["dotnet", "build", "-c", "Release"], check=True, cwd=tmp)
    for k in [0, 1, 1, 0]:
        before = time.perf_counter()
        raw = subprocess.check_output(["dotnet", "bin/Release/net10.0/Probe.dll", inputs[k]], cwd=tmp, env=env)
        wall = (time.perf_counter() - before) * 1000
        runs.append(dict(k=k, process_ms=wall, **json.loads(raw)))

result = {"dll_sha256": [hashlib.sha256(p.read_bytes()).hexdigest() for p in inputs], "runs": runs}
output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
