"""Replay the three trusted Purity packages against the same 128 callers and helper in one compilation."""
import argparse
import json
import os
from pathlib import Path
import platform
import shutil
from statistics import median
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "projects"))
from edits import perf, load

ARMS = ("beta3", "beta4", "beta5")
COMPARISONS = (("beta3", "beta4"), ("beta4", "beta5"), ("beta3", "beta5"))
COSTS = ("ms", "cpu_ms", "allocated_bytes")
GENERATION = ["generate_" + c for c in COSTS]
REQUEST = [stage + "_" + c for stage in ("bind", "document", "subsequent_build") for c in COSTS]


def setup(root, packages):
    perf.setup(root)
    perf.prepare(root, "inputs", 128)
    host = root / "host"
    host.mkdir()
    shutil.copyfile(HERE.parent / "projects/Project.csproj", host / "Project.csproj")
    shutil.copyfile(HERE / "Program.cs", host / "Program.cs")
    perf.run(host, "build", "-c", "Release", "-p:UseSharedCompilation=false", "-p:NuGetAudit=false", "-m:1")
    inputs = {}
    for arm, path in zip(ARMS, packages):
        with ZipFile(path) as archive:
            identity = ET.fromstring(archive.read(perf.PRODUCT + ".nuspec"))
            if (identity.findtext(".//{*}id") != perf.PRODUCT or
                    identity.findtext(".//{*}version") != "1.0.0-beta." + arm[-1] or archive.testzip() or
                    len(set(archive.namelist())) != len(archive.namelist())):
                raise ValueError("Invalid package " + str(path))
        inputs[arm] = load(root, arm, path)
    return inputs, host / "bin/Release/net10.0/Project.dll"


def summarize(groups, section, baseline, candidate):
    result = {}
    for metric in (GENERATION if section == "generate" else REQUEST):
        def value(run):
            if section == "generate":
                return run[metric]
            if section == "initial":
                return run["initial"][metric]
            return median(e[metric] for e in run["edits"])
        a = [value(group[baseline]) for group in groups]
        b = [value(group[candidate]) for group in groups]
        change = 100 * (median(y / x for x, y in zip(a, b)) - 1) if all(a) else None
        result[metric] = dict(baseline=median(a), candidate=median(b), paired_percent=change,
                              pairs_lower=sum(y < x for x, y in zip(a, b)))
    return result


def compare(root, paths):
    inputs, runner = setup(root, paths)
    groups, proofs, versions = [], {}, set()
    for i in range(6):
        # Rotate one position every two runs. Swap the first pair in the
        # second run, so each edit direction covers every version/slot pair.
        rotation = ARMS[i // 2:] + ARMS[:i // 2]
        order = rotation if i % 2 == 0 else (rotation[1], rotation[0], rotation[2])
        clock_first = i % 2 == 0
        group = dict(order=order, clock_first=clock_first)
        for arm in order:
            run = json.loads(perf.run(root, runner, root / "inputs", arm + ".dll", str(clock_first), str(i == 0)))
            versions.add((run["roslyn"], run["runtime"]))
            if (len(versions) != 1 or run["processors"] != 4 or not run["precancelled"] or
                    run["concurrent_snapshots"] != (4 if i == 0 else 0) or run["initial"]["clock"] or
                    [s["clock"] for s in run["edits"]] != [clock_first, not clock_first] * 3):
                raise ValueError("Unexpected environment or edit sequence")
            for sample in (run["initial"], *run["edits"]):
                clock = sample["clock"]
                if (sample["diagnostics"] != (129 if clock else 0) or
                        sample["proof"] != proofs.setdefault(clock, sample["proof"])):
                    raise ValueError(f"Different diagnostics in group {i + 1}, {arm}, clock={clock}")
            group[arm] = run
        groups.append(group)
        print("Completed", i + 1, order, "clock first", clock_first, flush=True)
    summaries = {f"{old}_to_{new}": {phase: summarize(groups, phase, old, new)
                                    for phase in ("generate", "initial", "edits")}
                 for old, new in COMPARISONS}
    return dict(sdk=perf.SDK, system=platform.platform(), inputs=inputs, callers=128, groups=groups, summary=summaries)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in (*ARMS, "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    if args.output.exists() or not args.output.parent.is_dir():
        parser.error("Choose a new output file in an existing folder")
    os.environ.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_UI_LANGUAGE="en-US",
                      DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_USE_MSBUILD_SERVER="0")
    with TemporaryDirectory() as directory:
        result = compare(Path(directory).resolve(), [args.beta3, args.beta4, args.beta5])
    with args.output.open("x", encoding="utf-8") as output:
        output.write(json.dumps(result, indent=2) + "\n")
    for pair, info in result["summary"].items():
        print(pair, {k: (round(s["paired_percent"], 1), s["pairs_lower"]) for k, s in info["edits"].items()
                     if s["paired_percent"] is not None})
