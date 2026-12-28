"""Rebuild the alpha and run consumers against only the packed .nupkg files."""
import argparse
import hashlib
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import urllib.request
import zipfile

base = Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("--fetch", action="store_true", help="download the pinned Invariants release if missing")
parser.add_argument("--jit", action="store_true", help="print x64 JIT comparison when available")
parser.add_argument("--no-pack", action="store_true", help="verify the supplied packages directly")
args = parser.parse_args()

dependency = base / "packages/Immutive.Invariants.1.0.0.nupkg"
release = "https://github.com/Immutive/Immutive/releases/download/invariants%2Fv1.0.0/"
expected = "af53fd73c530ba2e5295454cf2cfee72e8179c63c3399ccd9127f3edb7703a0b"

def prepare_dependency():
    if dependency.is_file():
        data = dependency.read_bytes()
    elif args.fetch:
        with urllib.request.urlopen(release + dependency.name, timeout=60) as response:
            data = response.read()
    else:
        sys.exit(f"Place {dependency.name} in packages/ or run verify.py --fetch.")
    if hashlib.sha256(data).hexdigest() != expected:
        sys.exit(f"Unexpected SHA-256 for {dependency.name}. Expected {expected}.")
    if not dependency.exists():
        dependency.parent.mkdir(exist_ok=True)
        with dependency.open("xb") as package:
            package.write(data)
    print(f"Verified {dependency.name} SHA-256 {expected}", flush=True)

def run(*command, measure=False):
    env = dict(os.environ)
    if measure:
        env["DOTNET_TieredCompilation"] = "0"
    subprocess.run(command, cwd=base, env=env, check=True)

# A new cache prevents a previous package built under this local version from being selected.
prepare_dependency()
(base / "artifacts").mkdir(exist_ok=True)
with tempfile.TemporaryDirectory(dir=base / "artifacts") as tmp:
    os.environ.update(NUGET_PACKAGES=tmp, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    run("dotnet", "--version")
    if not args.no_pack:
        run("dotnet", "pack", "src/Immutive.Updates", "-c", "Release", "-warnaserror",
            "--disable-build-servers")
    with zipfile.ZipFile(base / "packages/Immutive.Updates.0.1.0-alpha.4.nupkg") as package:
        for member in ("analyzers/dotnet/cs/Immutive.Updates.Generator.dll",
                       "lib/net10.0/Immutive.Updates.dll", "lib/net10.0/Immutive.Updates.xml"):
            package.getinfo(member)
        if package.testzip() is not None:
            raise RuntimeError("Invalid package.")
    run("dotnet", "build", "Immutive.Updates.slnx", "-c", "Release", "-warnaserror",
        "--disable-build-servers", "-m:1")
    for folder in ("samples/Orders", "tests/GeneratorTests", "tests/BatchTests", "samples/Planning"):
        if folder == "samples/Planning" and args.jit:
            run(sys.executable, "samples/Planning/verify-jit.py")
        else:
            assembly = f"{folder}/bin/Release/net10.0/{Path(folder).name}.dll"
            extra = ["--test"] if folder == "samples/Planning" else []
            run("dotnet", assembly, *extra, measure=True)
    run("dotnet", "samples/Planning/bin/Release/net10.0/Planning.dll", "--compare-grid", measure=True)
    run("dotnet", "samples/Planning/bin/Release/net10.0/Planning.dll", "--compare-delta", measure=True)
    run("dotnet", "samples/Planning/bin/Release/net10.0/Planning.dll", "--compare-parent", measure=True)
    run(sys.executable, "tests/GeneratorTests/check_diagnostics.py")
    run("dotnet", "run", "--project", "tests/DeriveProbe", "-c", "Release")
    run(sys.executable, "tests/DeriveProbe/check_diagnostics.py")
    print("All consumer and diagnostic checks passed.")
