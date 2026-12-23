"""Choose a workspace. The command and its acceptance criteria belong to that product."""
import os
import subprocess
import sys

if __package__:
    from .route import manifest, INV, IMM, ROOT
else:
    from route import manifest, INV, IMM, ROOT


def directory(key):
    product = manifest()[key]
    # The shipping source for Invariants remains under StructuralView for Source Link.
    return ROOT / ("products/Invariants" if key == INV else product["root"])


def check(key, release_packages=None):
    command = [sys.executable, "eng/ci.py"]
    if key == IMM and release_packages is not None:
        command += ["--release-packages", str(release_packages.resolve())]
    subprocess.run(command, cwd=directory(key), check=True)


if __name__ == "__main__":
    check(os.environ["PRODUCT"])
