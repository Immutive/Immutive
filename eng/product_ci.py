"""Invoke existing product checks. Only this dispatcher knows the checkout layout."""
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

from route import manifest, SV, VC, INV, IMM, ROOT


def check(key):
    product = ROOT / manifest()[key]["root"]

    def run(*args, cwd=product):
        print("+", *args, flush=True)
        subprocess.run(args, cwd=cwd, check=True)

    def contracts(name):
        for target in ["net10.0", "net11.0"]:
            run("dotnet", "run", "--project", "tests/" + name, "-f", target, "-c", "Release")

    if key == VC:
        run("dotnet", "test", "tests/Immutive.ValueCollections.Tests", "-c", "Release",
            "--logger", "trx", "--collect", "XPlat Code Coverage")
    elif key == INV:
        contracts("InvariantsContracts")
        contracts("InvariantsEditingContracts")
    elif key == IMM:
        if sys.platform == "linux":
            run(sys.executable, "-u", "eng/candidate.py", cwd=ROOT)
        else:
            contracts("Contracts")
            # Check the real analyzer in clean Windows SDK consumers as well.
            with TemporaryDirectory() as directory:
                feed = Path(directory) / "feed"
                commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=product, text=True).strip()
                run("dotnet", "pack", "src/Immutive.Immutability", "--no-restore", "-c", "Release", "-o", feed)
                run(sys.executable, "eng/verify_package.py", feed, commit, Path(directory) / "quality.json")
    elif key == SV:
        # Run the upstream preflight and case verifier. Package consumers use the
        # monorepo repository URL and are checked separately in the integration job.
        run(sys.executable, "eng/dev.py", "check", "quick")
        run("dotnet", "build", "StructuralView.slnx", "-c", "Release", "-warnaserror", "-m:2")
        run(sys.executable, "-c", "import sys; sys.path.insert(0,'eng'); "
            "import verify; verify.contracts(verify.index(verify.ROOT))")
        if sys.platform == "linux":
            for target in ["net10.0", "net11.0"]:
                out = product / "artifacts" / "aot" / target
                run("dotnet", "publish", "tests/StructuralView.AotSmoke", "-c", "Release",
                    "-r", "linux-x64", "-f", target, "-warnaserror", "-m:1", "-o", out)
                run(out / "StructuralView.AotSmoke")
    else:
        raise ValueError(key)


if __name__ == "__main__":
    check(os.environ["PRODUCT"])
