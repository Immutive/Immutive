"""Compare a fixed SDK console consumer against one or two isolated local packages."""
import argparse
import csv
from pathlib import Path
import os
import shutil
from statistics import median
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
NAME = "Immutive.StateMachines"


def build(package, temp, compact):
    with ZipFile(package) as archive:
        manifest = ET.fromstring(archive.read(NAME + ".nuspec")).find("{*}metadata")
        if manifest.findtext("{*}id") != NAME:
            raise ValueError(f"Unexpected package {package}")
        version = manifest.findtext("{*}version")
        binary = archive.read(f"lib/net10.0/{NAME}.dll")
    temp.mkdir()
    (temp / "packages").mkdir()
    shutil.copyfile(package, temp / "packages" / f"{NAME}.{version}.nupkg")
    for source in (HERE / "Study.csproj", HERE / "Program.cs",
                   HERE.parent / "Directory.Build.props", HERE.parent / "NuGet.Config"):
        shutil.copyfile(source, temp / source.name)
    subprocess.run(["dotnet", "build", "-c", "Release", "-p:StateMachinesVersion=" + version,
                    f"-p:CompactHand={str(compact).lower()}", "-v", "quiet"],
                   check=True, cwd=temp, timeout=120)
    app = temp / "bin/Release/net10.0"
    if (app / f"{NAME}.dll").read_bytes() != binary:
        raise ValueError("Restored binary does not match the requested package")
    return version, app / "Study.dll"


def write(path, rows):
    with path.open("w", encoding="utf-8", newline="") as stream:
        csv.writer(stream, lineterminator="\n").writerows(rows)


def collect(apps, output):
    env = dict(os.environ, DOTNET_TieredCompilation="0")
    if hasattr(os, "sched_setaffinity"):
        os.sched_setaffinity(0, {min(os.sched_getaffinity(0))})
    samples = [["version", "process", "case", "jobs", "pair", "hand_ns", "api_ns", "hand_B", "api_B"]]
    groups = {}
    live = {}
    for process in range(4):
        for version, dll in apps[::1 if process % 2 == 0 else -1]:
            data = subprocess.check_output(["dotnet", dll], text=True, env=env, cwd=dll.parent, timeout=90)
            rows = list(csv.reader(data.splitlines()))
            if len(rows) != 104:
                raise ValueError("Expected 100 timed pairs and four heap probes")
            for case, jobs, pair, h, a, hb, ab in rows:
                samples.append([version, process, case, jobs, pair, h, a, hb, ab])
                if case == "retained":
                    live.setdefault((version, jobs), []).append((int(hb), int(ab)))
                    continue
                times = (float(h), float(a), float(a) / float(h), float(hb), float(ab))
                groups.setdefault((version, case, jobs), []).append(times)
    summary = [["version", "case", "jobs", "per", "pairs", "hand_ns", "api_ns", "paired_ratio",
                "hand_alloc_B", "api_alloc_B", "hand_live_B", "api_live_B"]]
    for (version, case, jobs), rows in groups.items():
        if len(rows) != 40:
            raise ValueError("Missing timed pairs")
        rebuild = case == "rebuild"
        heap = live[(version, jobs)] if rebuild else []
        retained = [median(col) for col in zip(*heap)] if rebuild else ["", ""]
        summary.append([version, case, jobs, "resource" if rebuild else "job", len(rows),
                        *(round(median(col), 3) for col in zip(*rows)), *retained])
    output.mkdir(parents=True, exist_ok=True)
    write(output / "samples.csv", samples)
    write(output / "summary.csv", summary)
    print((output / "summary.csv").read_text(encoding="utf-8"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", type=Path, help="Optional alpha 2 .nupkg")
    parser.add_argument("--compact-hand", action="store_true", help="Specialize the handwritten index to counter receipts")
    parser.add_argument("--candidate", type=Path, default=HERE.parent / "packages" / f"{NAME}.0.1.0-alpha.3.nupkg")
    parser.add_argument("--output", type=Path, default=HERE.parent / "artifacts/study")
    args = parser.parse_args()
    os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    os.environ.pop("NUGET_PACKAGES", None)
    with TemporaryDirectory() as temp:
        inputs = [args.candidate] if not args.baseline else [args.baseline, args.candidate]
        apps = [build(package, Path(temp) / str(i), args.compact_hand) for i, package in enumerate(inputs)]
        if len({version for version, _ in apps}) != len(apps):
            raise ValueError("Choose different baseline and candidate versions")
        collect(apps, args.output)


if __name__ == "__main__":
    main()
