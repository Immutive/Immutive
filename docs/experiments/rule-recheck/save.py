from build import APPS
from pathlib import Path
import shutil
import sys
source, out=map(Path,sys.argv[1:])
if not (source / ".trial-536").exists(): raise ValueError("Expected trial")
out.mkdir()
for folder,_,_ in APPS.values():
    path=Path("examples") / folder / "bin/Release/net10.0"
    shutil.copytree(source/path, out/path)
