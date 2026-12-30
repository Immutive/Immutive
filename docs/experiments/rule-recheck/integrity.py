"""Check every checked-in application input, including the three linked workflow rules."""
from pathlib import Path
import subprocess
import sys

repo=Path(sys.argv[1]).resolve()
paths=subprocess.check_output(["git","ls-files","-z","examples","design","products/StateMachines/samples/Workflows"],
                             cwd=repo,text=True).split("\0")
for folder in sys.argv[2:]:
    root=Path(folder).resolve()
    changed=[p for p in paths if p and (repo/p).read_bytes()!=(root/p).read_bytes()]
    if changed: raise ValueError(changed)
    print("Tracked files equal",len(paths)-1)
