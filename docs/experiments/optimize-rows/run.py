"""Compare actual applications against one build of the products. Use a trusted local checkout."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
from xml.etree import ElementTree as ET
import zipfile

HERE = Path(__file__).resolve().parent
CASES = [
    ("FactorySimulator/Checks", "FactorySimulator.Checks", "Factory", [], 7),
    ("ConfigurationEditor", "ConfigurationEditor", "Configuration", ["--check"], 1),
    ("BusinessDataManagement", "BusinessDataManagement", "Business", ["--check"], 1),
]


def compare(args, tmp, prepare=None):
    root = args.root.resolve(strict=True)
    package = args.package.resolve(strict=True)
    with zipfile.ZipFile(package) as z:
        version = ET.fromstring(z.read("Immutive.Optimize.nuspec")).findtext(".//{*}version")
    digest = hashlib.sha512(package.read_bytes()).digest()
    print("Package", version, digest.hex())
    for name in ("design", "products"):
        shutil.copytree(root / name, tmp / name, ignore=shutil.ignore_patterns("bin", "obj", "artifacts"))
    for mode in args.modes:
        folder = tmp
        examples = folder / "examples"
        shutil.copytree(root / "examples", examples, ignore=shutil.ignore_patterns("bin", "obj"))

        drivers = prepare(tmp) if prepare else HERE
        trial = examples / "Directory.Build.targets"
        assert not trial.exists()
        for directory, project, driver, checks, count in CASES:
            cwd = examples / directory
            config = ET.Element("Project")
            group = ET.SubElement(config, "ItemGroup")
            if mode != "plain":
                ET.SubElement(group, "PackageReference", Include="Immutive.Optimize", Version=f"[{version}]")
                props = ET.SubElement(config, "PropertyGroup")
                ET.SubElement(props, "RestoreAdditionalProjectSources").text = str(package.parent)
                if mode != "auto" and args.late:
                    ET.SubElement(props, "ImmutiveOptimize").text = mode
            generated = cwd / "obj/Release/net10.0/generated"
            dll = cwd / f"bin/Release/net10.0/{project}.dll"
            def build():
                ET.ElementTree(config).write(trial, encoding="utf-8")
                start = time.perf_counter()
                subprocess.run(["dotnet", "build", project + ".csproj", "-c", "Release", "-v:q", "-m:1",
                                "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
                                "-p:EmitCompilerGeneratedFiles=true",
                                *([] if args.late or mode in ("plain", "auto") else ["-p:ImmutiveOptimize=" + mode])], cwd=cwd, check=True)
                return round(time.perf_counter() - start, 3)

            elapsed = build()
            libraries = json.loads((cwd / "obj/project.assets.json").read_text())["libraries"]
            if mode == "plain":
                assert not any(x.startswith("Immutive.Optimize/") for x in libraries)
            else:
                assert base64.b64decode(libraries["Immutive.Optimize/" + version]["sha512"]) == digest
            files = list(generated.rglob("*.cs"))
            sites = sum(f.read_text(encoding="utf-8-sig").count("scope.IndexedRows<") for f in files)
            print("build", mode, project, elapsed, dll.stat().st_size,
                  len(files), sum(f.stat().st_size for f in files), "bindings", sites, flush=True)
            assert sites == (count if mode in ("auto", "explain") else 0)
            subprocess.run(["dotnet", dll, *checks], cwd=cwd, check=True)
            if mode in ("off", "explain"):
                continue
            ET.SubElement(group, "Compile", Remove="Program.cs")
            for f in ("Measure", driver):
                ET.SubElement(group, "Compile", Include=str(drivers / (f + ".cs")))
            build()
        examples.rename(tmp / mode)
    if not args.stage:
        measure(tmp, args.modes)


def measure(tmp, modes):
    results = {}
    for directory, project, _, _, _ in CASES:
        for mode in modes:
            if mode in ("off", "explain"):
                continue
            cwd = tmp / mode / directory
            dll = cwd / f"bin/Release/net10.0/{project}.dll"
            run = subprocess.run(["dotnet", dll], cwd=cwd, check=True, text=True, stdout=subprocess.PIPE,
                                 timeout=120, env=dict(os.environ, DOTNET_TieredCompilation="0"))
            lines = [line.split() for line in run.stdout.splitlines() if line.startswith("trial ")]
            assert lines
            for row in lines:
                print(mode, *row[1:], flush=True)
                assert results.setdefault(row[1], row[2]) == row[2]


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("package", type=Path)
    cli.add_argument("--root", type=Path, default=HERE.parents[2])
    cli.add_argument("--modes", nargs="+", choices=["plain", "off", "auto", "explain"], default=["plain", "auto", "off"])
    cli.add_argument("--late", action="store_true", help="Set off via Directory.Build.targets to check import order")
    cli.add_argument("--stage", type=Path, help="Keep builds in a fresh directory for separate timing")
    cli.add_argument("--measure", type=Path, help="Only run previously staged drivers")
    args = cli.parse_args()
    if args.measure:
        measure(args.measure.resolve(), args.modes)
    elif args.stage:
        args.stage.mkdir()
        compare(args, args.stage.resolve())
    else:
        with tempfile.TemporaryDirectory() as tmp:
            compare(args, Path(tmp))
