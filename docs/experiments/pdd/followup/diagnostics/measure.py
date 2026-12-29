"""Alternate two source builds. Each CSV row reports the median of 11 launches of Roslyn."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

here = Path(__file__).resolve().parent
os.chdir(here)
if len(sys.argv) != 3:
    raise SystemExit("usage: python3 measure.py BASELINE_REPO CANDIDATE_REPO")
with tempfile.TemporaryDirectory() as root:
    for variant, repo in zip(["baseline", "candidate"], sys.argv[1:]):
        subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                        "-p:Repo=" + str(Path(repo).resolve()), "-t:Rebuild"], check=True, stdout=sys.stderr)
        shutil.copytree(here / "bin/Release/net11.0", Path(root) / variant)
    print("round,variant,ms,allocated_bytes", flush=True)
    for i in range(5):
        order = ["candidate", "baseline"] if i % 2 else ["baseline", "candidate"]
        for v in order:
            result = subprocess.check_output(["dotnet", str(Path(root) / v / "Probe.dll"), "--measure"],
                                             text=True, env=dict(os.environ, DOTNET_TieredCompilation="0",
                                                                 DOTNET_PROCESSOR_COUNT="1"))
            print(f"{i + 1},{v},{result.strip()}", flush=True)
