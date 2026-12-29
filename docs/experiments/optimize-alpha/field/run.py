"""python3 run.py /tmp/field407 --feed /tmp/packages --out /tmp/field415 [--rounds 3]"""
import argparse
import hashlib
import os
import shutil
import statistics
import subprocess
import time
from pathlib import Path
from zipfile import ZipFile

parser = argparse.ArgumentParser(description="Offline binary consumer experiment. Use a new output directory.")
parser.add_argument("prepared", type=Path, help="Output of #407 prepare.py")
parser.add_argument("--feed", type=Path, required=True, help="Local package directory")
parser.add_argument("--qc", type=Path, help="Use official QuantConnect.Common 2.5.18356 nupkg instead of building Parse.cs")
parser.add_argument("--out", type=Path, required=True)
parser.add_argument("--rounds", type=int, default=3)
parser.add_argument("--base-only", action="store_true")
args = parser.parse_args()
here = Path(__file__).resolve().parent
prepared, feed, out = [p.resolve() for p in (args.prepared, args.feed, args.out)]
if not feed.is_dir() or args.rounds < 1 or out.is_relative_to(here.parents[3]):
    parser.error("Use a local feed, positive rounds, and an output path outside the repo.")

# #407. Hash sorted paths relative to each cohort together with exact file contents.
for name, expected in [
    ("Ledger", "c3c4a7d48275d1fdbf60f756a36a7a9d0866a21fff6c4f2afa5e0e2c7a0a7fd8"),
    ("Lean", "35bfad18b23e104f3ad1824f6c412b5d45cd7a992870520759ba0b60e411e5a2"),
]:
    if name == "Lean" and args.qc:
        if hashlib.sha256(args.qc.read_bytes()).hexdigest() != "a665a533d0d7b3181eae69c2f009160de7b577b96958c2f5bc6c7815b20146c0":
            parser.error("Expected QuantConnect.Common 2.5.18356 nupkg")
        continue
    folder = prepared / name
    digest = hashlib.sha256()
    paths = sorted(p.relative_to(folder).as_posix() for p in folder.rglob("*.cs"))
    for path in paths:
        digest.update(path.encode() + b"\0" + hashlib.sha256((folder / path).read_bytes()).digest())
    if digest.hexdigest() != expected:
        parser.error(f"Unexpected source set in {folder}: {digest.hexdigest()}")

out.mkdir(parents=True)
config = out / "NuGet.Config"
config.write_text("<configuration><packageSources><clear/></packageSources></configuration>")
os.environ.update(NUGET_PACKAGES=str(out / "packages"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
                  DOTNET_NOLOGO="1")

def dotnet(name, *cmd):
    subprocess.run(["dotnet", *cmd], cwd=out / name, check=True)

def setup(name, project, source, *props):
    (out / name).mkdir()
    for f in (project + ".csproj", source):
        shutil.copyfile(here / f, out / name / f)
    dotnet(name, "restore", "--configfile", config, "--source", feed, "-p:NuGetAudit=false", *props)

def build(name, *props):
    start = time.perf_counter()
    dotnet(name, "build", "-c", "Release", "--no-restore", "-t:Rebuild", "-v:q", "-clp:ErrorsOnly", *props)
    return round((time.perf_counter() - start) * 1000, 1)

for name in ("NLedger", "QuantConnect.Common"):
    if name == "QuantConnect.Common" and args.qc:
        dest = out / name / "bin/Release/net10.0/QuantConnect.Common.dll"
        dest.parent.mkdir(parents=True)
        with ZipFile(args.qc) as package:
            dest.write_bytes(package.read("lib/net10.0/QuantConnect.Common.dll"))
        print("Using official QuantConnect.Common 2.5.18356 net10.0 DLL", flush=True)
        continue
    props = [f"-p:Library={name}", f"-p:Prepared={prepared}"]
    setup(name, "Library", "EnumStub.cs", *props)
    build(name, *props)

modes = ["plain"] if args.base_only else ["plain", "package"]
timings = {name: [] for name in modes}
for name in modes:
    setup(name, "Consumer", "Program.cs", f"-p:WithOptimizer={name == 'package'}")
for i in range(args.rounds):
    for name in modes[::1 if i % 2 == 0 else -1]:
        timings[name].append(build(name, f"-p:WithOptimizer={name == 'package'}"))
for name in modes:
    folder = out / name
    dll = folder / "bin/Release/net10.0/Consumer.dll"
    generated = sum(p.stat().st_size for p in (folder / "obj/Release/net10.0/generated").rglob("*.cs"))
    if (name == "package") != bool(generated):
        raise RuntimeError(f"Unexpected generated files for {name}")
    print(f"{name}: Rebuild ms={timings[name]} median={statistics.median(timings[name])} "
          f"generated={generated} B Consumer.dll={dll.stat().st_size} B", flush=True)
    subprocess.run(["dotnet", dll], cwd=folder, check=True, env={**os.environ, "DOTNET_TieredCompilation": "0"})
