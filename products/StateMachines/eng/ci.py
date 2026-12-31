"""Check the standalone package or consume it alongside Invariants in a clean project."""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
NAME = "Immutive.StateMachines"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/StateMachinesVersion")
PACKAGE = f"{NAME}.{VERSION}.nupkg"


def check_integration(feed):
    with TemporaryDirectory() as tmp:
        work = Path(tmp)
        sample = work / "samples/Constrained"
        for name in ("global.json", "NuGet.Config"):
            shutil.copyfile(ROOT / name, work / name)
        with ZipFile(feed / PACKAGE) as archive:
            archive.extract("Directory.Build.props", work)
            for name in ("Program.cs", "Screening.cs", "Constrained.csproj", "README.md", "README.ja.md"):
                archive.extract(f"samples/Constrained/{name}", work)

        # The sample has a known standalone default. Exercise the exact candidate in the integrated feed.
        dependency, = feed.glob("Immutive.Invariants.[0-9]*.nupkg")
        with ZipFile(dependency) as archive:
            metadata = ET.fromstring(archive.read("Immutive.Invariants.nuspec"))
            version = metadata.findtext("{*}metadata/{*}version")
        env = dict(os.environ, InvariantsVersion=version, NUGET_PACKAGES=str(work / "cache"), DOTNET_NOLOGO="1")
        subprocess.run(["dotnet", "restore", sample, "--source", feed], cwd=work, env=env, check=True)
        output = subprocess.check_output(["dotnet", "run", "-c", "Release", "--no-restore", "--project", sample],
                                         cwd=work, env=env, text=True)
        for name in ("README.md", "README.ja.md"):
            examples = re.findall(r"```text\n(.*?)\n```", (sample / name).read_text(encoding="utf-8"), re.S)
            if examples != [output.strip()]:
                raise ValueError(f"Constrained differs from {name}: {output}")
        for product in (NAME, "Immutive.Invariants"):
            package, = feed.glob(f"{product}.[0-9]*.nupkg")
            with ZipFile(package) as archive:
                if (sample / f"bin/Release/net10.0/{product}.dll").read_bytes() != archive.read(f"lib/net10.0/{product}.dll"):
                    raise ValueError(f"Unexpected assembly for {product}")
        print("PASS Constrained from package, both READMEs and both assemblies")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--integration-feed", type=Path)
    mode.add_argument("--release-packages", type=Path)
    options = parser.parse_args()
    if options.integration_feed:
        check_integration(options.integration_feed.resolve())
    else:
        args = [sys.executable, "-B", "verify.py"]
        if options.release_packages:
            args.extend(["--package", options.release_packages.resolve() / PACKAGE])
        if sys.platform == "linux" and (ROOT.parent / "Purity").is_dir():
            args.extend(["--repo", ROOT.parents[1]])
        subprocess.run(args, cwd=ROOT, check=True)
