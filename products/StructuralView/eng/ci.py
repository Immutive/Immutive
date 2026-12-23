"""Run all managed contracts, including Invariants + Editing, or run Linux Native AOT separately."""
import argparse
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]


def run(*args):
    print("+", *args, flush=True)
    subprocess.run(args, cwd=ROOT, check=True)


def check():
    run(sys.executable, "eng/dev.py", "check", "quick")
    run("dotnet", "build", "StructuralView.slnx", "-c", "Release", "-warnaserror", "-m:2")
    run(sys.executable, "-c", "import sys; sys.path.insert(0,'eng'); "
        "import verify; verify.contracts(verify.index(verify.ROOT), parallel=True)")


def aot():
    for target in ("net10.0", "net11.0"):
        out = ROOT / "artifacts" / "aot" / target
        run("dotnet", "publish", "tests/StructuralView.AotSmoke", "-c", "Release",
                "-r", "linux-x64", "-f", target, "-warnaserror", "-m:1", "-o", out)
        run(out / "StructuralView.AotSmoke")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--aot", action="store_true", help="Run only the Linux Native AOT smoke tests")
    if parser.parse_args().aot:
        aot()
    else:
        check()
