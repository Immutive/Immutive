"""Check the same compiled application with the replacement library only."""
from pathlib import Path
import sys, shutil, subprocess as sp
key = sys.argv[1]   # P0 ... P3
assert key in ("P0", "P1", "P2", "P3", "Q0", "Q1", "Q2", "Q3")
dst = Path(key) / "checks/bin/Release/net8.0"
shutil.copytree(Path("C"+key[1]) / "checks/bin/Release/net8.0", dst)
dll = "Immutive.ValueCollections.dll"
new = Path(sys.argv[2]).resolve()
assert new.name == dll and (dst / dll).read_bytes() != new.read_bytes()
shutil.copy(new, dst / dll)
for args in ([],["upstream"]):
    sp.run(["dotnet","Tests.dll",*args], cwd=dst,check=True)
