"""Build the two existing examples in a fresh scratch directory. No edits to the checkout."""
from pathlib import Path
import argparse
import os
import shutil
import subprocess
import sys

here = Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("source", type=Path)
parser.add_argument("stage", type=Path)
parser.add_argument("--measure", action="store_true")
parser.add_argument("--reverse", action="store_true")
parser.add_argument("--resume", action="store_true")
parser.add_argument("--negative", action="store_true")
args = parser.parse_args()
root = args.stage.resolve()
marker = root / ".trial-253"
source = args.source.resolve()
if root == source or any(source / folder in root.parents for folder in ("design","examples","products")):
    raise ValueError("Use a new stage outside products, examples and design")
if args.resume or args.measure or args.negative:
    if (root / ".git").exists() or not marker.is_file() or marker.read_text() != str(source):
        raise ValueError("Expected the stage created by this trial")
else:
    root.mkdir()
    for folder in ["design","examples","products"]:
        shutil.copytree(args.source / folder, root / folder, ignore=shutil.ignore_patterns("bin", "obj", "artifacts"))
    marker.write_text(str(source))
    subprocess.run([sys.executable, "-B", here / "extend.py", root], check=True)

for project, driver in [("ConfigurationEditor", "Configuration"), ("BusinessDataManagement", "Business")]:
    cwd = root / "examples" / project
    dll = cwd / f"bin/Release/net10.0/{project}.dll"
    if args.measure:
        subprocess.run(["dotnet", dll, "--measure"] + (["--reverse"] if args.reverse else []), cwd=cwd, env=dict(os.environ, DOTNET_TieredCompilation="0"), check=True)
        continue
    shutil.copyfile(here / (driver + ".cs"), cwd / "Program.cs")
    for name in ["Source.cs", "Measure.cs"]:
        shutil.copyfile(here / name, cwd / name)
    cmd = ["dotnet", "build", project + ".csproj", "-c", "Release", "-m:1", "-v:q",
           "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
           "-p:EmitCompilerGeneratedFiles=true", "-p:UseSharedCompilation=false"]
    if args.negative:
        probe = cwd / "WrongType.cs"
        call = ("Budget(Minimum: name, Capacity: n, Allocated: n)" if driver == "Configuration"
                else "Allocation(OnHand: n, Reserved: n, Quantity: name)")
        with probe.open("x") as f:
            f.write(f"using {project}; namespace Trial; internal static class Wrong {{ internal static void Test(Source n, string name) => Bind.{call}; }}")
        try:
            run = subprocess.run(cmd, cwd=cwd, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            if not run.returncode or "WrongType.cs" not in run.stdout or "CS1503" not in run.stdout:
                raise ValueError(run.stdout)
            print(project, "rejected wrong type CS1503")
        finally:
            probe.unlink()
        continue
    subprocess.run(cmd, cwd=cwd, check=True)
    files = list((cwd / "obj/Release/net10.0/generated/Immutive.Invariants.Generator").rglob("*.Factory.g.cs"))
    factory, = files
    print(driver, "factory", factory.stat().st_size, "bytes")
    subprocess.run(["dotnet", dll], cwd=cwd, check=True)
