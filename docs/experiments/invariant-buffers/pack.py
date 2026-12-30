"""Build the pinned Invariants tree as a local package with a completely separate consumer cache."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess

here = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("checkout", type=Path)
parser.add_argument("output", type=Path)
parser.add_argument("--local", action="store_true", help="Use a distinct prerelease version for the demo.")
args = parser.parse_args()
repo, out = args.checkout.resolve(), args.output.resolve()
demo = "1.1.0-local.529"
out.mkdir()
feed = out / "feed"
feed.mkdir()
sv = repo / "products/StructuralView"
revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=sv, text=True).strip()
build = out / "product"
for component in ["Inputs", "Immutive.Invariants", "Immutive.Invariants.Generator"]:
    shutil.copytree(sv / "src" / component, build / "src" / component,
                    ignore=shutil.ignore_patterns("obj", "bin"))
shutil.copy2(sv / "src/Directory.Build.props", build / "src")
for name in ["LICENSE", "Directory.Build.props"]:
    shutil.copy2(sv / name, build)
cmd = ["dotnet", "pack", "src/Immutive.Invariants", "-c", "Release", "-o", feed, "-m:1",
       "-p:UseSharedCompilation=false", "-p:EnableSourceControlManagerQueries=false",
       "-p:EnableSourceLink=false", "-p:RepositoryCommit=" + revision]
if args.local:
    cmd.append("-p:InvariantsVersion=" + demo)
subprocess.run(cmd, cwd=build, check=True)
(out / "NuGet.Config").write_text('<configuration><packageSources><clear/><add key="local" value="feed"/></packageSources></configuration>\n')
env = dict(os.environ, NUGET_PACKAGES=str(out / "cache"))
env.pop("RestoreSources", None)
shutil.copytree(here / "Orders", out / "Orders", ignore=shutil.ignore_patterns("obj", "bin"))
if args.local:
    project = out / "Orders/Orders.csproj"
    project.write_text(project.read_text().replace('Version="1.1.0"', f'Version="[{demo}]"'))
subprocess.run(["dotnet", "build", "Orders", "-c", "Release", "-m:1", "-p:UseSharedCompilation=false"],
               cwd=out, env=env, check=True)
files = list((out / 'Orders/obj/Release/net10.0/generated').rglob("*.Factory.g.cs"))
dll = out / "Orders/bin/Release/net10.0/Orders.dll"
print("source", len(files), sum(f.stat().st_size for f in files), "assembly", dll.stat().st_size)
subprocess.run(["dotnet", dll], cwd=out, check=True)
