"""Check the submitted source mapping using offline package mirrors and a fresh cache."""
import argparse
import hashlib
from pathlib import Path
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import os

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("project", type=Path, help="disposable B output of link.py")
p.add_argument("config", type=Path, help="nuget.config from the B submission")
p.add_argument("mirror", type=Path, help="offline mirror of public dependencies")
p.add_argument("package", type=Path, help="local nupkg directory containing just one version")
opt = p.parse_args()
root = opt.project.resolve(strict=True)
artifact, = opt.package.resolve(strict=True).glob("*.nupkg")
sources = ET.parse(opt.config)
locations = {"PowerToysPublicDependencies": opt.mirror, "Immutive": opt.package}
used = set()
for elem in sources.findall("./packageSources/add"):
    key = elem.get("key")
    used.add(key)
    elem.set("value", str(locations[key].resolve(strict=True)))
if used != set(locations):
    p.error("unexpected package sources")
with tempfile.TemporaryDirectory(dir=root) as temp:
    cache = Path(temp) / "packages"
    local = Path(temp) / "offline.config"
    sources.write(local, encoding="utf-8")
    common = ["Parse.csproj", "-p:UseImmutive=true", "-p:NuGetAudit=false",
              "-p:UseSharedCompilation=false", "-m:1"]
    env = dict(os.environ, NUGET_PACKAGES=str(cache), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               TESTINGPLATFORM_TELEMETRY_OPTOUT="1")
    def run(command, *extra):
        subprocess.run(["dotnet", command, *common, *extra], cwd=root, check=True, env=env)
    run("restore", "--configfile", str(local), "--force")
    actual, = (cache / "immutive.invariants").glob("*/*.nupkg")
    if actual.read_bytes() != artifact.read_bytes():
        raise RuntimeError("unexpected package content")
    print("checked", hashlib.sha256(actual.read_bytes()).hexdigest(), flush=True)
    run("test", "--no-restore", "-c", "Release", "--results-directory", str(root / "results"),
        "--logger", "trx;LogFileName=mapped.trx")
