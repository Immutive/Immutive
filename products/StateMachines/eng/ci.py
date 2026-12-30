"""Run the package contracts with the product SDK, including independent analyzer probes on Linux."""
from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
args = [sys.executable, "-B", "verify.py"]
if sys.platform == "linux" and (root.parent / "Purity").is_dir():
    args.extend(["--repo", str(root.parents[1])])
subprocess.run(args, cwd=root, check=True)
