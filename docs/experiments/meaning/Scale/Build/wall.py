"""Measure consumer builds. Build.dll and the analyzer must already be compiled."""
import os
from pathlib import Path
import shutil
from statistics import median
from subprocess import run
from tempfile import TemporaryDirectory
from time import perf_counter

HERE = Path(__file__).resolve().parent
TOOL = HERE / "bin/Release/net10.0/Build.dll"
GENERATOR = HERE / "../../Purity/Generator/bin/Release/net10.0/Generator.dll"
SHAPES = [("chain", 8), ("chain", 62), ("dense", 62), ("many", 32)]
BUILD = ["build", "--no-restore", "-c", "Release", "-m:1", "-v:q", "-p:UseSharedCompilation=false"]
PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup><Analyzer Include="../Generator.dll" /></ItemGroup>
</Project>
"""


def timed(folder, *args):
    start = perf_counter()
    process = run(["dotnet", *args], cwd=folder, capture_output=True, text=True)
    seconds = perf_counter() - start
    if process.returncode:
        raise RuntimeError(process.stdout + process.stderr)
    return seconds


def sample(folder):
    source = folder / "Input.cs"
    dll = folder / "obj/Release/net10.0/Consumer.dll"
    rebuild = timed(folder, *BUILD, "-t:Rebuild")
    before = dll.read_bytes()
    stamp = dll.stat().st_mtime_ns
    unchanged = timed(folder, *BUILD)
    if dll.stat().st_mtime_ns != stamp or dll.read_bytes() != before:
        raise RuntimeError("Unchanged build rewrote the intermediate assembly")
    text = source.read_text(encoding="utf-8")
    old, new = "s.X0 + 1;", "s.X0 + 2;"
    if text.index("s.X0 + ") != text.find(old):
        old, new = new, old
    source.write_text(text.replace(old, new, 1), encoding="utf-8")
    edit = timed(folder, *BUILD)
    if dll.read_bytes() == before:
        raise RuntimeError("F0 edit did not change the assembly")
    return rebuild, unchanged, edit


def main():
    os.environ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    os.environ.pop("DOTNET_TieredCompilation", None)
    with TemporaryDirectory(prefix="derive-wall-") as tmp:
        root = Path(tmp)
        shutil.copyfile(GENERATOR, root / "Generator.dll")
        run(["dotnet", "--version"], cwd=root, check=True)
        rows = {}
        for kind, size in SHAPES:
            folder = root / f"{kind}{size}"
            folder.mkdir()
            (folder / "Consumer.csproj").write_text(PROJECT, encoding="utf-8")
            timed(folder, str(TOOL), "--write", kind, str(size), "Input.cs")
            restore = timed(folder, "restore", "-m:1", "-v:q")
            print(f"{folder.name} restore (excluded) {restore:.3f}s", flush=True)
            rows[folder] = []
        print("seconds: Rebuild unchanged edit", flush=True)
        for _ in range(3):
            for folder, times in rows.items():
                times.append(sample(folder))
                print(folder.name, *(f"{t:.3f}" for t in times[-1]), flush=True)
        for folder, times in rows.items():
            print("median", folder.name, *(f"{median(col):.3f}" for col in zip(*times)))


if __name__ == "__main__":
    main()
