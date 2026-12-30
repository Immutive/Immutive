"""Run both suites in a separate copy without the editing hook."""
from pathlib import Path
import subprocess
import sys
import build

source, root = (Path(s).resolve() for s in sys.argv[1:])
if root == source or source in root.parents:
    raise ValueError("Use a new scratch directory outside the checkout")
build.stage(source, root)
for script in ["Analysis/prepare.py", "Engine/install.py", "isolate.py"]:
    subprocess.run([sys.executable, "-B", build.HERE / script, root], check=True)
for driver in [False, True]:
    for name in build.APPS:
        build.run(root, name, "trace", driver)
