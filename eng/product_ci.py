"""Choose a workspace. The command and its acceptance criteria belong to that product."""
import hashlib
import os
import subprocess
import sys
from tempfile import TemporaryDirectory
from pathlib import Path

if __package__:
    from . import packages
    from .route import check_manifest, INV, IMM, ROLLING, PURITY, OPTIMIZE, STATE_MACHINES, MEMOIZATION, INTERNING, SEMANTIC_COLLECTIONS, ROOT
else:
    import packages
    from route import check_manifest, INV, IMM, ROLLING, PURITY, OPTIMIZE, STATE_MACHINES, MEMOIZATION, INTERNING, SEMANTIC_COLLECTIONS, ROOT


def directory(key):
    product = check_manifest()[key]
    # The shipping source for Invariants remains under StructuralView for Source Link.
    return ROOT / ("products/Invariants" if key == INV else product["root"])


def check(key, release_packages=None):
    command = [sys.executable, "eng/ci.py"]
    if key in (IMM, ROLLING, PURITY, STATE_MACHINES) and release_packages is not None:
        command += ["--release-packages", str(release_packages.resolve())]
    subprocess.run(command, cwd=directory(key), check=True)


def verify_package(key):
    if key in (MEMOIZATION, INTERNING, SEMANTIC_COLLECTIONS):
        return  # Source-only. No package to verify.
    # These products consume their own packages on both OSes.
    if key not in (IMM, ROLLING, PURITY, OPTIMIZE, STATE_MACHINES):
        with TemporaryDirectory() as directory:
            packages.pack(Path(directory), only=check_manifest()[key]["packages"])


if __name__ == "__main__":
    product = os.environ["PRODUCT"]
    if product == STATE_MACHINES:
        # Retain the isolated source build comparison. Only the integrated assembly is exercised below.
        subprocess.run([sys.executable, "-B", "verify.py", "--rebuild-only"], cwd=directory(product), check=True)
        # Exercise the release settings on both runners, without uploading a package.
        with TemporaryDirectory() as tmp:
            feed = Path(tmp)
            packages.pack(feed, only=[packages.STATE_MACHINES_ID])
            package, = feed.glob("*.nupkg")
            before = hashlib.sha256(package.read_bytes()).hexdigest()
            check(product, feed)
            if hashlib.sha256(package.read_bytes()).hexdigest() != before:
                raise ValueError("StateMachines package changed during verification")
            print(f"PASS {package.name} SHA-256 {before}", flush=True)
    else:
        check(product)
    if sys.platform == "linux":
        verify_package(product)
