"""Run the restored contracts again under coverlet, separately for each runtime."""
import os
import shutil
import subprocess
from xml.etree import ElementTree as ET
from zipfile import ZipFile


ASSEMBLY = "Immutive.Invariants"
APP = "InvariantsContracts"


def read_coverage(path, target):
    root = ET.parse(path).getroot()
    # Cobertura totals are assembly-specific only when this is the sole package.
    if root.tag != "coverage" or [p.get("name") for p in root.findall("./packages/package")] != [ASSEMBLY]:
        raise ValueError("Expected coverage of Immutive.Invariants alone")
    row = {"component": "runtime-" + target}
    for metric in ("lines", "branches"):
        hit, total = (int(root.get(metric + "-" + key, "")) for key in ("covered", "valid"))
        if not 0 <= hit <= total or not total or (metric == "lines" and not hit):
            raise ValueError(f"Invalid {target} {metric} coverage: {hit}/{total}")
        row[metric] = [hit, total]
    return row


def measure_runtime(home, package, targets):
    # The net10.0 library is shared by the net10.0 and net11.0 consumers.
    with ZipFile(package) as archive:
        expected = archive.read(f"lib/net10.0/{ASSEMBLY}.dll")
    work = home / "coverage"
    work.mkdir()
    tools = work / "tools"
    config = work / "NuGet.Config"
    config.write_text('<configuration><packageSources><clear/>'
                      '<add key="nuget.org" value="https://api.nuget.org/v3/index.json"/>'
                      '</packageSources></configuration>', encoding="utf-8")
    subprocess.run(["dotnet", "tool", "install", "coverlet.console", "--version", "6.0.4",
                    "--configfile", config, "--tool-path", tools], cwd=home, check=True)
    rows = []
    for target in targets:
        # Instrument an isolated copy, never the feed or the original test output.
        folder = work / target
        app = shutil.copytree(home / APP / "bin/Release" / target, folder / "app")
        if (app / (ASSEMBLY + ".dll")).read_bytes() != expected:
            raise ValueError(f"{target} runtime differs from the package")
        binary = app / (APP + ".dll")
        subprocess.run([tools / "coverlet", binary, "--target", "dotnet",
                        "--targetargs", f'--roll-forward LatestPatch "{binary}"',
                        "--exclude-assemblies-without-sources", "None",
                        "--include", f"[{ASSEMBLY}]*", "--format", "cobertura",
                        "--output", str(folder) + os.sep], cwd=app, check=True)
        rows.append(read_coverage(folder / "coverage.cobertura.xml", target))
    return rows
