"""Build the Windows Playground against a clean package feed and exercise both native controls."""
import os
from pathlib import Path
import shutil
import sys
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from package_set import BLAZOR, DEPENDENCIES, INVARIANTS, pack_set, runtime_path, ui_config, verify_hashes
from verify_matrix import TARGETS, launch

ROOT = Path(__file__).resolve().parents[1]
SAMPLE = ROOT / "examples/DesktopPlayground"


def check_published(app, packages, version, *, invariants_version=None):
    for file in ("DesktopPlayground.exe", "coreclr.dll", "System.Windows.Forms.dll", "PresentationFramework.dll"):
        if not (app / file).is_file():
            raise ValueError(f"Windows Playground に {file} がありません。")
    check_libraries(app, packages, version, invariants_version)


def check_libraries(app, packages, version, invariants_version):
    # Both native UIs and their dependencies, without the browser or build-time analyzers.
    desktop = DEPENDENCIES.keys() - {BLAZOR}
    if {file.stem for file in app.glob("Immutive.*.dll")} != desktop:
        raise ValueError("Windows Playground の Immutive DLL の構成が候補版と一致しません。")
    for name in desktop:
        selected = invariants_version if name == INVARIANTS and invariants_version else version
        with ZipFile(packages / f"{name}.{selected}.nupkg") as archive:
            if (app / f"{name}.dll").read_bytes() != archive.read(runtime_path(name) + ".dll"):
                raise ValueError(f"Windows Playground の {name}.dll が候補版と一致しません。")


def verify(packages, version, *, clipboard=False, publish=None, invariants_version=None, measure_grid=False):
    if measure_grid and os.name != "nt":
        raise RuntimeError("--measure-grid requires Windows to run both grids")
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
        flags = ["--clipboard"] if clipboard else []
        for target in TARGETS:
            dll = root / "bin/Release" / (target + "-windows") / "Play.dll"
            command = launch(dll, target, shared_framework="Microsoft.WindowsDesktop.App")
            check_libraries(dll.parent, packages, version, invariants_version)
            if os.name == "nt":
                subprocess.run([*command, "--check", *flags], cwd=root, env=env, check=True, timeout=90)
                if measure_grid:
                    subprocess.run([*command, "--measure-grid"], cwd=root, env=env, check=True, timeout=300)
        if publish is not None:
            # Resolve the Windows runtime in the same project, isolated feed and package cache.
            app = root / "publish"
            subprocess.run(["dotnet", "publish", "-c", "Release", "-f", "net10.0-windows",
                            "-r", "win-x64", "--self-contained", "true", "-o", app,
                            "-p:AssemblyName=DesktopPlayground", "-p:DebugType=None", "-p:DebugSymbols=false",
                            "--disable-build-servers", "-warnaserror", "-m:1"], cwd=root, env=env, check=True)
            check_published(app, packages, version, invariants_version=invariants_version)
            subprocess.run([app / "DesktopPlayground.exe", "--check", *flags],
                           cwd=app, env=env, check=True, timeout=120)
            shutil.copytree(app, publish)


if __name__ == "__main__":
    with TemporaryDirectory() as folder:
        feed = Path(folder)
        version, hashes = pack_set(ROOT, feed)
        verify(feed, version, clipboard="--clipboard" in sys.argv, measure_grid="--measure-grid" in sys.argv)
        verify_hashes(feed, hashes)
