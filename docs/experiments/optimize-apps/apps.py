"""Build unmodified examples from the same tree, with or without a local nupkg."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree
import zipfile

BASE = "c708e0e6abc4820ae434fae2c8305ed5c0670f538edac3cfe6b9925513ba56f5"
HERE = Path(__file__).resolve().parent
FLAGS = ["-m:1", "-c", "Release", "-p:EnableSourceControlManagerQueries=false",
         "-p:EnableSourceLink=false", "-p:EmitCompilerGeneratedFiles=true"]
CASES = [
    ("FactorySimulator/Checks", "FactorySimulator.Checks", []),
    ("ConfigurationEditor", "ConfigurationEditor", ["--check"]),
    ("BusinessDataManagement", "BusinessDataManagement", ["--check"]),
]


def check(root, package, ref):
    revision = subprocess.check_output(
        ["git", "rev-parse", "--verify", "--end-of-options", ref + "^{commit}"],
        cwd=HERE.parents[2], text=True).strip()
    print("Testing", revision, flush=True)
    archive = root / "app.zip"
    subprocess.run(["git", "archive", "--format=zip", "-o", archive, revision,
                    "products", "examples", "design"], cwd=HERE.parents[2], check=True)
    with zipfile.ZipFile(archive) as snapshot:
        snapshot.extractall(root)
    examples = root / "examples"
    if package:
        # The import is scoped to examples. Leave every project and .cs file intact.
        with zipfile.ZipFile(package) as z:
            spec = ElementTree.fromstring(z.read("Immutive.Optimize.nuspec"))
        version = spec.findtext(".//{*}version")
        digest = hashlib.sha512(package.read_bytes()).digest()
        print("Immutive.Optimize", version, "sha512", digest.hex(), flush=True)
        project = ElementTree.Element("Project")
        group = ElementTree.SubElement(project, "ItemGroup")
        ElementTree.SubElement(group, "PackageReference", Include="Immutive.Optimize",
                               Version=f"[{version}]")
        properties = ElementTree.SubElement(project, "PropertyGroup")
        ElementTree.SubElement(properties, "RestoreAdditionalProjectSources").text = str(package.parent)
        ElementTree.ElementTree(project).write(examples / "Directory.Build.targets", encoding="utf-8")
        shutil.copytree(HERE / "Five", examples / "Five", ignore=shutil.ignore_patterns("bin", "obj"))
    cases = CASES + ([("Five", "Five", [])] if package else [])
    for directory, name, args in cases:
        cwd = examples / directory
        subprocess.run(["dotnet", "build", name + ".csproj", *FLAGS], cwd=cwd, check=True)
        obj = cwd / "obj"
        assets = json.loads((obj / "project.assets.json").read_text())["libraries"]
        if package:
            entry = assets[f"Immutive.Optimize/{version}"]
            if base64.b64decode(entry["sha512"]) != digest:
                raise ValueError("The restored package differs. Use a fresh NuGet cache.")
        elif any(key.startswith("Immutive.Optimize/") for key in assets):
            raise ValueError("Unexpected Optimize reference in baseline")
        files = list((obj / "Release/net10.0/generated").glob("Immutive.Optimize*/**/*.cs"))
        assembly = cwd / f"bin/Release/net10.0/{name}.dll"
        print(name, "assembly bytes", assembly.stat().st_size, "Optimize files", len(files),
              "bytes", sum(f.stat().st_size for f in files), flush=True)
        if name == "Five":
            if not files:
                raise RuntimeError("Expected at least one generated interceptor")
            for file in files:
                for line in file.read_text(encoding="utf-8-sig").splitlines():
                    if line.strip().startswith('// "'):
                        print(line.strip(), flush=True)
        subprocess.run(["dotnet", assembly, *args], cwd=cwd, check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", nargs="?", type=Path, help="Path to the trusted local Optimize nupkg")
    parser.add_argument("--ref", default=BASE, help="Trusted repository revision to test (default: first replay)")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="optimize-apps-") as work:
        check(Path(work), args.package.resolve(strict=True) if args.package else None, args.ref)
