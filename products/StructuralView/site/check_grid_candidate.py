"""Run the three grid checks against one unpublished, same-commit package feed."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

import build
import smoke

ROOT = Path(__file__).resolve().parents[1]
sys.path.append(str(ROOT / "eng"))
from package_set import BLAZOR, INVARIANTS, check_member, ui_config, verify_hashes
from products import CANDIDATE, SV, read
import verify_desktop


def copy_playground(root, version):
    # Keep links between sample projects. The packages supply the product and generators.
    # サンプル同士の参照は残し、製品と生成器はパッケージから取得する。
    for path in ("Directory.Build.props", "global.json", "src/Inputs/GridClipboard.cs",
                 "examples/ViewComposition/PricedLine.cs", "examples/DesktopPlayground/Program.cs",
                 "tests/OrderExample/Order.cs", "tests/OrderExample/Labels*.resx"):
        for source in ROOT.glob(path):
            target = root / source.relative_to(ROOT)
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, target)
    for path in ("site/Playground", "site/Playground.Core", "site/Scenarios", "examples/EditingDomain"):
        target = root / path
        shutil.copytree(ROOT / path, target, ignore=shutil.ignore_patterns("bin", "obj"))
        project = target / (target.name + ".csproj")
        tree = ET.parse(project)
        for group in tree.findall("ItemGroup"):
            for ref in group.findall("ProjectReference"):
                source = ref.attrib["Include"]
                if source.startswith("../../src/"):
                    group.remove(ref)
                    if not source.endswith(".Generator.csproj"):
                        ET.SubElement(group, "PackageReference", Include="Immutive." + Path(source).stem,
                                      Version=f"[{version}]")
        tree.write(project)


def browser(root, version, versions, hashes):
    copy_playground(root, version)
    cache = root / "packages"
    env = dict(os.environ, RestoreConfigFile=str(ui_config(root, website=True)), NUGET_PACKAGES=str(cache))
    project = root / "site/Playground"
    build.PUBLISH = root / "app"
    build.PUBLIC = smoke.PUBLIC = root / "pages"
    subprocess.run(["dotnet", "publish", project, "-c", "Release", "-o", build.PUBLISH, "-warnaserror",
                    "-m:1", "--disable-build-servers"], cwd=root, env=env, check=True)
    assets = json.loads((project / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    actual = {key: item["type"] for key, item in assets["libraries"].items() if key.startswith("Immutive.")}
    expected = {name: v for name, v in versions.items() if not name.endswith((".WinForms", ".Wpf"))}
    if actual != {f"{name}/{v}": "package" for name, v in expected.items()}:
        raise ValueError(f"Unexpected Playground references: {actual}")
    for name, v in expected.items():
        file = f"{name}.{v}.nupkg"
        if sha256((cache / name.lower() / v / file.lower()).read_bytes()).hexdigest() != hashes[file]:
            raise ValueError(f"Unexpected restored bytes for {file}")
    with ZipFile(root / "feed" / f"{BLAZOR}.{version}.nupkg") as archive:
        for asset in ("editor.css", "report.js", "grid.js"):
            if archive.read("staticwebassets/" + asset) != (ROOT / "src/StructuralView.Blazor/wwwroot" / asset).read_bytes():
                raise ValueError(f"Unexpected Blazor asset: {asset}")
    print("Playground packages verified", actual, flush=True)
    build.generate(components=True, version=version)
    with smoke.serve() as base:
        smoke.verify(base, components=True)


def check(feed, version):
    if os.name != "nt" or not re.fullmatch(CANDIDATE, version):
        raise ValueError("Use Windows and a valid StructuralView version")
    head = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    product = read(ROOT, SV)
    versions = dict.fromkeys(product.packages, version)
    versions[INVARIANTS] = product.minimum
    hashes = {}
    for name, v in versions.items():
        package = feed / f"{name}.{v}.nupkg"
        with ZipFile(package) as archive:
            check_member(archive, name, v, head, invariants_minimum=product.minimum)
        hashes[package.name] = sha256(package.read_bytes()).hexdigest()
    verify_hashes(feed, hashes)
    print(head, hashes, flush=True)
    verify_desktop.verify(feed, version, invariants_version=product.minimum)
    with TemporaryDirectory() as folder:
        root = Path(folder)
        shutil.copytree(feed, root / "feed")
        browser(root, version, versions, hashes)
    verify_hashes(feed, hashes)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("feed", type=Path)
    parser.add_argument("version")
    args = parser.parse_args()
    check(args.feed.resolve(), args.version)
