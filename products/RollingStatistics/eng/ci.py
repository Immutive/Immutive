"""Exercise either a locally built package or the exact release candidate."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
ID = "Immutive.RollingStatistics"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")


def cpu():
    if platform.system() == "Linux":
        for line in Path("/proc/cpuinfo").read_text().splitlines():
            if line.startswith("model name"):
                return line.partition(":")[2].strip()
    if platform.system() == "Windows":
        return subprocess.check_output(
            ["powershell.exe", "-NoProfile", "-Command",
             "(Get-CimInstance Win32_Processor | Select-Object -First 1).Name"], text=True).strip()
    return platform.processor()


def check(archive, temp):
    print(f"{platform.system()} {platform.machine()} CPU={cpu()}", flush=True)
    print(archive.name, "SHA256=" + hashlib.sha256(archive.read_bytes()).hexdigest(), flush=True)
    library = temp / f"{ID}.dll"
    with zipfile.ZipFile(archive) as package:
        meta = ET.fromstring(package.read(ID + ".nuspec")).find("{*}metadata")
        if (meta.findtext("{*}id") != ID or meta.findtext("{*}version") != VERSION
                or meta.findtext("{*}license") != "MIT" or meta.findall(".//{*}dependency")):
            raise ValueError("Unexpected identity, version, license or dependencies")
        if (ROOT.parents[1] / ".git").exists():
            head = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
            if meta.find("{*}repository").get("commit") != head:
                raise ValueError("The candidate must come from this checkout")
        for name in ("skills/immutive-rollingstatistics/SKILL.md", "README.md", "README.ja.md", "LICENSE"):
            if package.read(name).decode().replace("\r\n", "\n") != (ROOT / name).read_text(encoding="utf-8"):
                raise ValueError(f"Unexpected {name}")
        library.write_bytes(package.read(f"lib/net10.0/{ID}.dll"))
        example, = re.findall(r"```csharp\n(.*?)```", package.read("README.md").decode().replace("\r\n", "\n"), re.S)
        translated, = re.findall(r"```csharp\n(.*?)```", package.read("README.ja.md").decode().replace("\r\n", "\n"), re.S)
        if example != translated:
            raise ValueError("Examples differ between languages")

    # Restore test tools normally. Reference the staged library directly so
    # a previously cached build of the same version cannot mask a change.
    tests = ROOT / "tests" / "Contracts"
    subprocess.run(["dotnet", "test", "Contracts.csproj", "-c", "Release", f"-p:TestLibrary={library}",
                    "--logger", "console;verbosity=detailed", "--collect", "XPlat Code Coverage",
                    "--results-directory", str(temp / "results"), "--",
                    "DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.ExcludeAssembliesWithoutSources=None",
                    f"DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include=[{ID}]*"],
                   cwd=tests, check=True)
    if (tests / "bin/Release/net10.0" / library.name).read_bytes() != library.read_bytes():
        raise ValueError("Tests used a different assembly")
    report, = (temp / "results").rglob("coverage.cobertura.xml")
    coverage = ET.parse(report).getroot()
    for unit in ("lines", "branches"):
        hits, total = (int(coverage.get(f"{unit}-{key}")) for key in ("covered", "valid"))
        print(f"{unit} {hits}/{total}", flush=True)
        if hits == 0:
            raise ValueError(f"No {unit} covered")

    # Execute the packaged example with no other source or previously restored package.
    feed = temp / "feed"
    feed.mkdir()
    shutil.copyfile(archive, feed / archive.name)
    app = temp / "example"
    app.mkdir()
    (app / "Program.cs").write_text(example, encoding="utf-8")
    (app / "Example.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <RestoreSources>$(MSBuildProjectDirectory)/../feed</RestoreSources>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="{ID}" Version="[{VERSION}]" /></ItemGroup>
</Project>
""", encoding="utf-8")
    subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(app)], cwd=ROOT,
                   env={**os.environ, "NUGET_PACKAGES": str(temp / "cache")}, check=True)
    if (app / "bin/Release/net10.0" / library.name).read_bytes() != library.read_bytes():
        raise ValueError("Example used a different assembly")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-packages", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        temp = Path(directory)
        source = args.release_packages
        if source is None:
            source = temp / "build"
            subprocess.run(["dotnet", "pack", f"src/{ID}", "-c", "Release", "-o", str(source)],
                           cwd=ROOT, check=True)
        check(source / f"{ID}.{VERSION}.nupkg", temp)


if __name__ == "__main__":
    main()
