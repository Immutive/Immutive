"""Compare two trusted Purity packages or analyzer DLLs against a live project reference."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import platform
from statistics import median
import shutil
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

sys.path.insert(0, str(Path.cwd()))
from eng import performance as perf

HERE = Path(__file__).resolve().parent
ARMS = ("baseline", "candidate")
METRICS = ("bind_ms", "document_ms", "document_cpu_ms", "document_allocated_bytes",
           "subsequent_build_ms", "subsequent_build_cpu_ms", "subsequent_build_allocated_bytes")


def setup(root):
    perf.setup(root)
    source = perf.prepare(root, "inputs", 128)
    host = root / "host"
    host.mkdir()
    for file in ("Project.csproj", "Program.cs"):
        shutil.copyfile(HERE / file, host / file)
    perf.run(host, "build", "-c", "Release", "-p:UseSharedCompilation=false", "-p:NuGetAudit=false", "-m:1")
    return source, host / "bin/Release/net10.0/Project.dll"


def load(root, arm, path):
    if path.suffix == ".nupkg":
        with ZipFile(path) as package:
            dll = package.read("analyzers/dotnet/cs/" + perf.ANALYZER)
    else:
        dll = path.read_bytes()
    (root / (arm + ".dll")).write_bytes(dll)
    return {"name": path.name, "sha256": sha256(path.read_bytes()).hexdigest(), "dll_sha256": sha256(dll).hexdigest()}


def summary(samples, initial):
    output = {}
    for metric in METRICS:
        def values(arm):
            return [row[arm]["initial"][metric] if initial else
                    median(edit[metric] for edit in row[arm]["edits"]) for row in samples]
        a, b = map(values, ARMS)
        output[metric] = dict(baseline=median(a), candidate=median(b),
                              paired_percent=100 * (median(y / x for x, y in zip(a, b)) - 1),
                              pairs_lower=sum(y < x for x, y in zip(a, b)))
    return output


def measure(root, files, output, rounds=6):
    inputs = {arm: load(root, arm, path) for arm, path in zip(ARMS, files)}
    source, runner = root / "inputs", root / "host/bin/Release/net10.0/Project.dll"
    result = dict(sdk=perf.SDK, system=platform.platform(), inputs=inputs, processors=os.environ["DOTNET_PROCESSOR_COUNT"],
                  groups=[], callers=128)
    proofs = {}
    for group in range(rounds):
        order = ARMS if group % 2 == 0 else ARMS[::-1]
        clock_first = group % 4 in (0, 3)
        sample = dict(order=order, clock_first=clock_first)
        for arm in order:
            run = json.loads(perf.run(root, runner, source, arm + ".dll", str(clock_first)))
            if (run["concurrent_snapshots"] != 4 or run["initial"]["clock"]
                    or [s["clock"] for s in run["edits"]] != [clock_first, not clock_first] * 3):
                raise ValueError("Unexpected edit sequence")
            for s in [run["initial"], *run["edits"]]:
                clock = s["clock"]
                if s["diagnostics"] != (128 if clock else 0) or s["proof"] != proofs.setdefault(clock, s["proof"]):
                    raise ValueError("Edited diagnostics differ across runs or versions")
            sample[arm] = run
        result["groups"].append(sample)
        result["initial"] = summary(result["groups"], True)
        result["edits"] = summary(result["groups"], False)
        print(group + 1, order, clock_first, {k: (round(v["paired_percent"], 1), v["pairs_lower"])
              for k, v in result["edits"].items()}, flush=True)
        output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in (*ARMS, "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    if args.output.exists():
        parser.error("Choose an unused output file")
    os.environ.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_UI_LANGUAGE="en-US",
                      DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_USE_MSBUILD_SERVER="0")
    with TemporaryDirectory() as directory:
        root = Path(directory).resolve()
        setup(root)
        measure(root, [args.baseline, args.candidate], args.output)
