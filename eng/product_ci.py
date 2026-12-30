"""Choose a workspace. The command and its acceptance criteria belong to that product."""
import os
import subprocess
import sys
from tempfile import TemporaryDirectory
from pathlib import Path

if __package__:
    from . import packages
    from .route import check_manifest, INV, IMM, PURITY, OPTIMIZE, STATE_MACHINES, ROOT
else:
    import packages
    from route import check_manifest, INV, IMM, PURITY, OPTIMIZE, STATE_MACHINES, ROOT


def directory(key):
    product = check_manifest()[key]
    # The shipping source for Invariants remains under StructuralView for Source Link.
    return ROOT / ("products/Invariants" if key == INV else product["root"])


def check(key, release_packages=None):
    command = [sys.executable, "eng/ci.py"]
    if key == IMM and release_packages is not None:
        command += ["--release-packages", str(release_packages.resolve())]
    subprocess.run(command, cwd=directory(key), check=True)


def verify_package(key):
    if key not in (IMM, PURITY, OPTIMIZE, STATE_MACHINES):  # These products consume their own packages on both OSes.
        with TemporaryDirectory() as directory:
            packages.pack(Path(directory), only=check_manifest()[key]["packages"])


if __name__ == "__main__":
    product = os.environ["PRODUCT"]
    check(product)
    if sys.platform == "linux":
        verify_package(product)
