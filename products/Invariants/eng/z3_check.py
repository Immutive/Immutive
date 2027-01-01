"""Exercise the opt-in tool from a package. Only this CI check downloads Z3."""
import argparse
import hashlib
from pathlib import Path
import platform
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


SOURCE = Path(__file__).resolve().parents[2] / "StructuralView"
TAG = "z3-4.15.4"
# Upstream release ZIPs, https://github.com/Z3Prover/z3/releases/tag/z3-4.15.4
ARCHIVES = {
    "linux": ("glibc-2.39", "a41b690e89c343931471506cdc6d957b6044a200fd2d240cc017432afdff7d3e"),
    "win32": ("win", "842ddadfd5a0612da8834da559502257895af88f103cd2c18ff76f3a4743e661"),
}


def download(directory):
    if sys.platform not in ARCHIVES or platform.machine().lower() not in ("amd64", "x86_64"):
        raise ValueError("The pinned Z3 downloads support Linux and Windows x64 only.")
    suffix, digest = ARCHIVES[sys.platform]
    name = f"{TAG}-x64-{suffix}"
    archive = directory / "z3.zip"
    subprocess.run(["curl", "-q", "--fail", "--silent", "--show-error", "--location", "--proto", "=https",
                    "--max-time", "120", "--retry", "3", "--output", archive,
                    f"https://github.com/Z3Prover/z3/releases/download/{TAG}/{name}.zip"], check=True)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != digest:
        raise ValueError(f"Unexpected SHA-256 for {name}.zip")

    # Use fixed entry and output names. These are the VC++ DLLs imported by this z3.exe.
    files = ("z3.exe", "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll") if sys.platform == "win32" else ("z3",)
    with ZipFile(archive) as package:
        for file in files:
            (directory / file).write_bytes(package.read(f"{name}/bin/{file}"))
    executable = directory / files[0]
    executable.chmod(0o700)
    return executable


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-packages", type=Path, help="Use an existing package directory instead of packing.")
    parser.add_argument("--z3", type=Path, help="Use this trusted absolute executable path instead of downloading.")
    args = parser.parse_args()
    if args.z3 is not None and (not args.z3.is_absolute() or not args.z3.is_file()):
        parser.error("--z3 requires an absolute path to an existing executable")
    with TemporaryDirectory(prefix="Invariants Z3 ") as temp:
        work = Path(temp).resolve()
        if args.release_packages is None:
            feed = work / "packages"
            subprocess.run(["dotnet", "pack", "src/Immutive.Invariants", "-c", "Release", "-o", feed],
                           cwd=SOURCE, check=True)
        else:
            feed = args.release_packages.resolve()
        package, = feed.glob("Immutive.Invariants.[0-9]*.nupkg")
        before = hashlib.sha256(package.read_bytes()).hexdigest()
        solver = args.z3 if args.z3 is not None else download(work)
        subprocess.run([solver, "--version"], check=True, timeout=15)
        subprocess.run([sys.executable, "-B", "tests/InvariantsContracts/z3.py", package, solver],
                       cwd=SOURCE, check=True)
        if hashlib.sha256(package.read_bytes()).hexdigest() != before:
            raise ValueError("Invariants package changed during verification")
        print(f"PASS {package.name} with Z3, package SHA-256 {before}", flush=True)


if __name__ == "__main__":
    main()
