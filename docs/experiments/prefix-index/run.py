"""Package and exercise the public API from a fresh, offline .NET project."""
import argparse
import os
from pathlib import Path
from shutil import copyfile
import subprocess
import tempfile

root = Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("--measure", type=Path, metavar="OUTPUT.csv")
args = parser.parse_args()


def dotnet(*command):
    subprocess.run(["dotnet", *command], cwd=work, env=env, check=True)


with tempfile.TemporaryDirectory() as folder:
    work = Path(folder)
    feed = work / "feed"
    feed.mkdir()
    (work / "NuGet.Config").write_text(
        '<configuration><packageSources><clear/><add key="local" value="feed"/></packageSources></configuration>'
    )
    env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"), NuGetAudit="false",
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    dotnet("pack", root / "src", "-c", "Release", "-o", feed, f"-p:RestoreSources={feed}")
    dotnet("new", "console", "--name", "Trial", "--framework", "net10.0", "-o", ".", "--no-restore")
    dotnet("add", "package", "Immutive.PrefixSums", "--version", "0.1.0-alpha.1", "--source", feed)
    for file in (root / "app").glob("*.cs"):
        copyfile(file, work / file.name)
    dotnet("build", "-c", "Release", "--no-restore", "-warnaserror")
    trial = work / "bin" / "Release" / "net10.0" / "Trial.dll"
    dotnet(trial)
    if args.measure:
        args.measure.parent.mkdir(parents=True, exist_ok=True)
        env["DOTNET_TieredCompilation"] = "0"
        dotnet(trial, "--measure", args.measure.resolve())
