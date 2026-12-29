"""Measure #382 and #385 in five alternating pairs of fresh processes.

Run python3 -B Baseline/compare.py /path/to/receiver-rules from retry-memory.
Inputs are pinned to 2f4bf9b. Each search includes Receiver.Build and Search.Infer
for NoAge, where one record is supplied and the attempt number is hidden.
Print decision timings cover 100,000 independent jobs with three decisions each.
They exclude inference, observation construction, keys, persistence and I/O.
"""
import argparse
import csv
import hashlib
import io
import os
from pathlib import Path
import subprocess
import sys
import tempfile


SOURCES = {
    "Receiver.csproj": "9df218d66f36cad2c0ac704589b7e305ad174ba95be831326e91aa40e59b90f4",
    "Receiver.cs": "2762c41eb40a9cb13f0bf6d36e04c4e69bbd5b27fcca67daafa370bb06f8a6b4",
    "Search.cs": "46d61cafb2a3b80cf8b4b224483279b1c9315b3d1b607546c199f1fead42388d",
    "Languages.cs": "8859abec7ff456b931bb3164891811d0a629866c2fdf5eb304ed50c66657adfc",
    "Rules.cs": "061a45da169d7e838355831c81d721b7196a199d1678fecf6ff0b51484e332c9",
    "Cases.cs": "3a8dff6624750c85131fa2e078b3e3f8034626f31b3d351cf76aaf5caed3a783",
    "Business/Goals.cs": "b6692c3b996b4840d816a62b4e1a88efdfef84ec25622aa104e194a913addeef",
    "NuGet.Config": "93ccc65d964a29195559068cca34e3060164342c1c287418b3faa99370617650",
}


def aggregate(results, path, record):
    rows = list(zip(*(csv.reader(io.StringIO(data)) for data in results), strict=True))
    data = io.StringIO()
    writer = csv.writer(data, lineterminator="\n")
    header = rows[0][0]
    index = header.index("median_us")
    writer.writerow([*header, "min_median_us", "max_median_us"])
    for samples in rows[1:]:
        if len({tuple(r[:index] + r[index+1:]) for r in samples}) != 1:
            raise ValueError(f"Inconsistent results {samples}")
        ordered = sorted(samples, key=lambda row: float(row[index]))
        writer.writerow([*ordered[len(ordered)//2], ordered[0][index], ordered[-1][index]])
    print(data.getvalue(), end="")
    if record:
        path.write_text(data.getvalue(), encoding="utf-8")


def compare(source, record):
    here = Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory() as directory:
        output = Path(directory)
        for name, digest in SOURCES.items():
            data = (source / name).read_bytes().replace(b"\r\n", b"\n")
            if hashlib.sha256(data).hexdigest() != digest:
                raise SystemExit(f"Expected #382 at 2f4bf9b, differing file {name}")
            (output / name).parent.mkdir(exist_ok=True)
            (output / name).write_bytes(data)
        (output / "Program.cs").write_bytes(Path(__file__).with_name("Measure.cs.txt").read_bytes())
        for project in (output / "Receiver.csproj", here / "Checks/Checks.csproj"):
            subprocess.run(["dotnet", "build", project, "-c", "Release"], cwd=project.parent,
                           check=True, stdout=sys.stderr)
        env = dict(os.environ, DOTNET_TieredCompilation="0", DOTNET_NOLOGO="1")
        previous, current = [], []
        for pair in range(5):
            for measure_old in (pair % 2 == 0, pair % 2 != 0):
                if measure_old:
                    previous.append(subprocess.check_output(["dotnet", "bin/Release/net10.0/Receiver.dll"],
                                                            cwd=directory, env=env, text=True))
                else:
                    subprocess.run(["dotnet", here / "Checks/bin/Release/net10.0/Checks.dll", output],
                                   cwd=here, env=env, check=True, stdout=sys.stderr)
                    current.append((output / "costs.csv").read_text())
        aggregate(previous, here / "Baseline/costs.csv", record)
        aggregate(current, here / "evidence/costs.csv", record)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--record", action="store_true")
    args = parser.parse_args()
    compare(args.source, args.record)
