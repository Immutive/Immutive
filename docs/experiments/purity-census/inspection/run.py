"""Run in products/Purity using two trusted NuGet packages or analyzer DLLs."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

sys.path.insert(0, str(Path.cwd()))
from eng import performance

HERE = Path(__file__).resolve().parent


def analyzer(path):
    if path.suffix == ".nupkg":
        with ZipFile(path) as package:
            return package.read("analyzers/dotnet/cs/" + performance.ANALYZER)
    return path.read_bytes()


def summarize(pairs):
    output = {}
    for metric in ("cpu_ms", "ms", "bytes"):
        ratios = [pair[1][metric] / pair[0][metric] for pair in pairs]
        output[metric] = {
            "baseline_median": median(pair[0][metric] for pair in pairs),
            "candidate_median": median(pair[1][metric] for pair in pairs),
            "paired_percent": round(100 * (median(ratios) - 1), 3),
            "paired_wins": sum(ratio < 1 for ratio in ratios),
        }
    return output


def run(folder, baseline, candidate):
    performance.setup(folder)
    workload = performance.prepare(folder, "workload", 128)
    for name in ("Probe.csproj", "Inner.cs"):
        shutil.copyfile(HERE / name, folder / name)
    performance.run(folder, "build", "Probe.csproj", "-c", "Release", "-p:NuGetAudit=false",
                    "-p:UseSharedCompilation=false", "-m:1")
    runner = folder / "bin/Release/net10.0/Probe.dll"
    inputs = []
    for label, path in [("baseline", baseline), ("candidate", candidate)]:
        binary = analyzer(path)
        target = folder / (label + ".dll")
        target.write_bytes(binary)
        inputs.append({"label": label, "name": path.name, "dll_sha256": sha256(binary).hexdigest()})
    env = dict(os.environ, DOTNET_PROCESSOR_COUNT="1", DOTNET_TieredCompilation="0")
    rows = json.loads(subprocess.check_output(["dotnet", runner, workload, "baseline.dll", "candidate.dll"],
                                              cwd=folder, env=env, text=True))
    if len(rows) != 48 or any(r["n"] != 768 for r in rows):
        raise ValueError("Incomplete probe")
    summary = {}
    for condition, name in ((True, "clock"), (False, "clean"), (None, "combined")):
        pairs = []
        for i in range(0, len(rows), 2):
            first, second = rows[i:i + 2]
            if first["i"] != second["i"] or first["clock"] != second["clock"] or {first["k"], second["k"]} != {0, 1}:
                raise ValueError("Mismatched pair")
            if condition is None or first["clock"] == condition:
                pairs.append(sorted([first, second], key=lambda x: x["k"]))
        summary[name] = summarize(pairs)
    return {"sdk": performance.SDK, "processors": 1, "tiered_compilation": False, "inputs": inputs,
            "summary": summary, "samples": rows}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    with TemporaryDirectory() as directory:
        data = run(Path(directory).resolve(), args.baseline, args.candidate)
    args.output.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(data["summary"], indent=2))
