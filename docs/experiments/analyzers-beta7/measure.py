"""Run in products/Purity. Supply the output file followed by four isolated builds or two packages."""
from hashlib import sha256
import argparse
import json
import os
from pathlib import Path
from statistics import median
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE / "projects"))
from edits import load, perf, METRICS

def digest(items):
    return sha256(b''.join(f.name.encode() + b'\0' + f.read_bytes() + b'\0' for f in sorted(items))).hexdigest()

def summarize(samples, arms, initial):
    def metrics(row):
        return {m: row["initial"][m] if initial else median(edit[m] for edit in row["edits"]) for m in METRICS}
    m = {arm: [metrics(group[arm]) for group in samples] for arm in arms}
    values = {arm: {k: median(row[k] for row in m[arm]) for k in METRICS} for arm in arms}
    pairs = [(arms[0], a) for a in arms[1:]] + [(a, arms[-1]) for a in arms[1:-1]]
    effects = {}
    for a, b in pairs:
        effects[b + "_over_" + a] = compare = {}
        for key in METRICS:
            ratios = [y[key] / x[key] for x, y in zip(m[a], m[b]) if x[key] > 0]
            if not ratios:
                continue
            compare[key] = dict(delta_pct=100 * (median(ratios) - 1), lower=sum(v < 1 for v in ratios), n=len(ratios))
    return dict(medians=values, effects=effects)

def measure(root, paths, output, modes):
    perf.setup(root)
    source = perf.prepare(root, "inputs", 128)
    arms = ["beta5", "selection", "generic", "beta6"] if len(paths) == 4 else ["beta6", "beta7"]
    series = dict(sdk=perf.SDK, source=digest(source.glob("*.cs")), callers=128,
                  inputs={arm: load(root, arm, f) for arm, f in zip(arms, paths)})
    for mode in modes:
        folder = root / mode
        folder.mkdir()
        for f in [HERE / mode / "Program.cs", HERE / "projects/Project.csproj"]:
            (folder / f.name).write_bytes(f.read_bytes())
        perf.run(folder, "build", "-c", "Release", "-m:1", "-p:UseSharedCompilation=false", "-p:NuGetAudit=false")
        runner = folder / "bin/Release/net10.0/Project.dll"
        series[mode] = data = dict(host=digest(folder.glob("*.*")), groups=[])
        proofs = {}
        for i in range(4 if len(arms) == 4 else 6):
            order = [arms[(i + j) % 4] for j in (0, 1, 3, 2)] if len(arms) == 4 else arms[::(-1)**i]
            clock_first = i % 4 in (0, 3)
            sample = dict(order=order, clock_first=clock_first)
            for arm in order:
                run = json.loads(perf.run(root, runner, source, arm + ".dll", str(clock_first), str(i == 0)))
                if (run["initial"]["clock"] or run["concurrent_snapshots"] != (4 if mode == "projects" or i == 0 else 0)
                        or (mode == "single" and not run["precancelled"])
                        or [s["clock"] for s in run["edits"]] != [clock_first, not clock_first] * 3):
                    raise ValueError("Unexpected edit sequence")
                for s in [run["initial"], *run["edits"]]:
                    clock = s["clock"]
                    count = 129 if mode == "single" else 128
                    if s["diagnostics"] != (count if clock else 0) or s["proof"] != proofs.setdefault(clock, s["proof"]):
                        raise ValueError("Diagnostics differ across runs or versions")
                sample[arm] = run
            data["groups"].append(sample)
            data["initial"] = summarize(data["groups"], arms, True)
            data["edits"] = summarize(data["groups"], arms, False)
            key = arms[-1] + "_over_" + arms[0]
            print(mode, i+1, {k: round(v["delta_pct"], 1) for k, v in data["edits"]["effects"][key].items()}, flush=True)
            output.write_text(json.dumps(series, indent=2) + "\n", encoding="utf-8")

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=["single", "projects"])
    parser.add_argument("output", type=Path)
    parser.add_argument("paths", type=Path, nargs="+")
    args = parser.parse_args()
    output, paths = args.output, args.paths
    if output.exists() or len(paths) not in (2, 4):
        sys.exit(__doc__)
    os.environ.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_UI_LANGUAGE="en-US",
                      DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_USE_MSBUILD_SERVER="0")
    with TemporaryDirectory() as directory:
        measure(Path(directory).resolve(), paths, output, [args.mode] if args.mode else ["single", "projects"])
