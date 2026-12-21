"""Build the Windows Playground against a clean package feed and exercise both native controls."""
import os
from pathlib import Path
import shutil
import sys
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

from package_set import pack_set, ui_config, verify_hashes
from verify_matrix import TARGETS, launch

ROOT = Path(__file__).resolve().parents[1]
SAMPLE = ROOT / "examples/DesktopPlayground"


def verify(packages, version, *, clipboard=False):
    with TemporaryDirectory() as folder:
        root = Path(folder)
        feed = root / "feed"
        shutil.copytree(packages, feed)
        for source in SAMPLE.glob("*.cs"):
            shutil.copy(source, root)
        shutil.copy(ROOT / "examples/EditingStorage/ShipmentFile.cs", root)
        shutil.copy(ROOT / "examples/EditingDomain/Shipment.cs", root)
        for resource in (ROOT / "examples/EditingDomain").glob("ShipmentText*.resx"):
            shutil.copy(resource, root)
        project = ET.parse(SAMPLE / "DesktopPlayground.csproj")
        platforms = [target + "-windows" for target in TARGETS]
        frameworks = project.find("PropertyGroup/TargetFramework")
        frameworks.tag = "TargetFrameworks"
        frameworks.text = ";".join(platforms)
        ET.SubElement(project.find("PropertyGroup"), "RootNamespace").text = "EditingDomain"
        for setting in ("Nullable", "ImplicitUsings"):
            ET.SubElement(project.find("PropertyGroup"), setting).text = "enable"
        items = project.find("ItemGroup")
        items.clear()
        for name in ("StructuralView.WinForms", "StructuralView.Wpf"):
            ET.SubElement(items, "PackageReference", Include="Immutive." + name, Version=f"[{version}]")
        project.write(root / "Play.csproj")
        env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"))
        subprocess.run(["dotnet", "restore", "--configfile", ui_config(root)], cwd=root, env=env, check=True)
        # The Windows Forms analyzers live in this temporary package cache.
        # Do not reuse a compiler server from a previous, already deleted cache.
        subprocess.run(["dotnet", "build", "--no-restore", "--disable-build-servers",
                        "-c", "Release", "-warnaserror", "-m:1"],
                       cwd=root, env=env, check=True)
        for target in TARGETS:
            dll = root / "bin/Release" / (target + "-windows") / "Play.dll"
            command = launch(dll, target, shared_framework="Microsoft.WindowsDesktop.App")
            if os.name == "nt":
                flags = ["--clipboard"] if clipboard else []
                subprocess.run([*command, "--check", *flags], cwd=root, env=env, check=True, timeout=90)


if __name__ == "__main__":
    with TemporaryDirectory() as folder:
        feed = Path(folder)
        version, hashes = pack_set(ROOT, feed)
        verify(feed, version, clipboard="--clipboard" in sys.argv)
        verify_hashes(feed, hashes)
