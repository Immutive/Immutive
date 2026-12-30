"""Compare the proof adapter across two local Purity revisions, without modifying either checkout."""
import io
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile

here = Path(__file__).resolve().parent
repo = here.parents[4]
base = "64276a82a23e257ec45c75ec9a0c5727345927941a12d3a062bdca8707c4a347"
candidate = "7b4085b6d8bf61ef12ad0310bbf4e0bbe24f1b97c19f289e05de2c09a6ad3bff"
if len(sys.argv) == 4:
    base, candidate = sys.argv[2:]
    if any(len(ref) not in (40, 64) or not all(ch in "0123456789abcdef" for ch in ref) for ref in (base, candidate)):
        raise ValueError("Use complete commit IDs")
elif len(sys.argv) != 2:
    raise ValueError("Expected a new directory and optionally the two complete commit IDs")
generator = "products/StructuralView/src/Immutive.Invariants.Generator"


def archive(path, revision, *paths):
    data = subprocess.check_output(["git", "archive", "--format=tar", revision, "--", *paths], cwd=repo)
    with tarfile.open(fileobj=io.BytesIO(data)) as tar:
        tar.extractall(path, filter="data")


def build(path, purity):
    path.mkdir()
    archive(path, base, generator, "products/StructuralView/src/Inputs",
            "products/StructuralView/Directory.Build.props", "products/StructuralView/src/Directory.Build.props",
            "products/StructuralView/src/Immutive.Invariants/Invariants.cs",
            "products/Immutability/src/Immutive.Immutability",
            *[f"examples/{app}/Model.cs" for app in ("ConfigurationEditor", "FactorySimulator", "BusinessDataManagement")])
    archive(path, purity, "products/Purity/src/Immutive.Purity")
    subprocess.run([sys.executable, "-B", here.parent / "prepare.py", path], check=True)
    (path / generator / "Access.cs").write_text('[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Crosscheck")]\n')
    probe = path / "probe"
    probe.mkdir()
    for file in ("Crosscheck.csproj", "Program.cs"):
        shutil.copyfile(here / file, probe / file)
    subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "-v:q", "-p:UseSharedCompilation=false",
                    "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false"], cwd=probe, check=True)
    output = subprocess.check_output(["dotnet", "bin/Release/net10.0/Crosscheck.dll"], cwd=probe, text=True)
    print(purity, output.strip(), sep="\n", flush=True)
    return output


root = Path(sys.argv[1]).resolve()
if root == repo or repo in root.parents:
    raise ValueError("Use a new working directory outside the checkout")
root.mkdir()
if build(root / "main", base) != build(root / "candidate", candidate):
    raise ValueError("Verdicts differ")
print("Matched")
