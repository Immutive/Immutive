"""Build the three existing applications without Optimize. Reuse the #482 operation drivers."""
from pathlib import Path
import argparse
import json
import os
import shutil
import subprocess
import sys

args = argparse.ArgumentParser()
args.add_argument("source", type=Path)
args.add_argument("drivers", type=Path)
args.add_argument("stage", type=Path)
args.add_argument("--measure", nargs="+", choices=["off", "default"])
opts = args.parse_args()
stage = opts.stage.resolve()
drivers = opts.drivers.resolve()
sys.path.insert(0, str(drivers))
from run import CASES

if opts.measure:
    results = {}
    for directory, project, *_ in CASES:
        for mode in opts.measure:
            cwd = stage / mode / directory
            dll = cwd / f"bin/Release/net10.0/{project}.dll"
            run = subprocess.run(["dotnet", dll], cwd=cwd, check=True, text=True,
                                 stdout=subprocess.PIPE, timeout=180,
                                 env=dict(os.environ, DOTNET_TieredCompilation="0"))
            lines = [line.split() for line in run.stdout.splitlines() if line.startswith("trial ")]
            assert lines
            for row in lines:
                assert results.setdefault(row[1], row[2]) == row[2]
                print(mode, *row[1:], flush=True)
    assert len(results) == 28
    sys.exit()

stage.mkdir()
for name in ("design", "products"):
    shutil.copytree(opts.source / name, stage / name, ignore=shutil.ignore_patterns("bin", "obj", "artifacts"))
for mode in ("default", "off"):
    examples = stage / mode
    shutil.copytree(opts.source / "examples", examples, ignore=shutil.ignore_patterns("bin", "obj"))
    if mode == "off":
        with (examples / ".editorconfig").open("x", encoding="utf-8") as f:
            f.write("[*.cs]\nimmutive_optimize = off\n")
    for directory, project, driver, checks, sites in CASES:
        cwd = examples / directory
        cmd = ["dotnet", "build", project + ".csproj", "-m:1", "-c", "Release", "-v:q",
               "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
               "-p:EmitCompilerGeneratedFiles=true", "-p:UseSharedCompilation=false"]
        subprocess.run(cmd, cwd=cwd, check=True)
        assets = json.loads((cwd / "obj/project.assets.json").read_text())["libraries"]
        assert not any(x.startswith("Immutive.Optimize/") for x in assets)
        files = list((cwd / "obj/Release/net10.0/generated").rglob("*.cs"))
        selected = sum(f.read_text(encoding="utf-8-sig").count("scope.IndexedRows<") for f in files)
        dll = cwd / f"bin/Release/net10.0/{project}.dll"
        print(mode, project, selected, "tables", len(files), "files", sum(f.stat().st_size for f in files),
              "source bytes", dll.stat().st_size, "DLL bytes", flush=True)
        assert selected == (0 if mode == "off" else sites)
        subprocess.run(["dotnet", dll, *checks], cwd=cwd, check=True)
        # Do not modify the original checkout or time any test runner.
        temp = cwd / "Directory.Build.targets"
        with temp.open("x", encoding="utf-8") as f:
            f.write('<Project><ItemGroup><Compile Remove="Program.cs" /></ItemGroup></Project>')
        shutil.copyfile(drivers / "Measure.cs", cwd / "Measure513.cs")
        shutil.copyfile(drivers / (driver + ".cs"), cwd / "Driver513.cs")
        subprocess.run(cmd, cwd=cwd, check=True)
