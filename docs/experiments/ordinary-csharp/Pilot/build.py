"""Time isolated no-restore SDK builds. First dotnet build Compiler -c Release, then python3 Pilot/build.py <prepared>."""
import argparse
from pathlib import Path
from shutil import copytree
from statistics import median
from subprocess import run
from tempfile import TemporaryDirectory
from time import perf_counter

HERE = Path(__file__).resolve().parent
ANALYZER = HERE.parent / "Compiler/bin/Release/net10.0/Compiler.dll"
COHORTS = {"Smart": 3, "Nop": 296, "Ledger": 292}


def measure(source, cohort, rounds, shared, skip_touch=False):
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        src = copytree(source / cohort, root / "src")
        files = sorted(src.rglob("*.cs"))
        if len(files) != COHORTS[cohort]:
            raise ValueError(f"Expected {COHORTS[cohort]} files for {cohort}")
        modes = ["base", "field"]
        samples = {m: [] for m in modes}
        sizes = {}

        def invoke(mode, action):
            props = [f"-p:FieldSource={src}", f"-p:Cohort={cohort}", f"-p:OptimizeField={mode == 'field'}",
                     "-p:RunAnalyzers=false", f"-p:UseSharedCompilation={shared}", f"-p:BaseIntermediateOutputPath={root / mode}/obj/",
                     f"-p:BaseOutputPath={root / mode}/bin/"]
            cmd = ["restore"] if action == "restore" else ["build", "-c", "Release", "--no-restore", f"-t:{action}"]
            start = perf_counter()
            result = run(["dotnet", *cmd, "Pilot.csproj", "--nologo", "-v:q", *props], cwd=HERE, capture_output=True)
            elapsed = (perf_counter() - start) * 1000
            if result.returncode:
                raise RuntimeError((result.stdout + result.stderr).decode(errors="replace"))
            return elapsed

        for mode in modes:
            invoke(mode, "restore")
        print(f"{cohort}: {len(files)} files, shared compiler={shared}; times in ms", flush=True)
        for i in range(rounds):
            for mode in modes[::1 if i % 2 == 0 else -1]:
                obj = root / mode / "obj/Release/net10.0"
                dll = obj / "Pilot.dll"
                rebuild = invoke(mode, "Rebuild")
                stamp = dll.stat().st_mtime_ns
                before = dll.read_bytes()
                timings = {"rebuild": rebuild}
                if not skip_touch:
                    files[0].touch()  # Independent copy. Same contents, newer input.
                    timings["touch"] = invoke(mode, "Build")
                    if dll.stat().st_mtime_ns <= stamp:
                        raise RuntimeError("Touch did not trigger recompilation")
                changed = dll.stat().st_mtime_ns
                timings["noop"] = invoke(mode, "Build")
                if dll.stat().st_mtime_ns != changed or before != dll.read_bytes():
                    raise RuntimeError("Expected a deterministic build followed by one skipped compilation")
                output = {p.name: p.stat().st_size for p in (obj / "generated").rglob("*.g.cs")}
                calls = output.get("Calls.g.cs", 0)
                marker = output.get("Immutive.PureAttribute.g.cs", 0)
                if (mode == "field") != bool(marker) or sum(output.values()) != calls + marker:
                    raise RuntimeError(f"Unexpected generated sources: {output}")
                size = (calls, marker, len(before))
                if sizes.setdefault(mode, size) != size:
                    raise RuntimeError("Generated size changed during measurement")
                samples[mode].append(timings)
                print(f"{i+1} {mode}", *(f"{k}={v:.1f}" for k,v in timings.items()), flush=True)
        for mode in modes:
            times = {k: round(median(d[k] for d in samples[mode]), 1) for k in samples[mode][0]}
            calls, marker, dll_size = sizes[mode]
            print(f"{cohort} {mode} median ms={times} generated={calls+marker} B "
                  f"(calls={calls}, purity={marker}) dll={dll_size} B delta={dll_size-sizes['base'][2]:+d} B", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--cohort", choices=COHORTS, nargs="+", default=list(COHORTS))
    parser.add_argument("--rounds", type=int, default=3)
    parser.add_argument("--shared", action="store_true", help="Enable the persistent SDK compiler server")
    parser.add_argument("--skip-touch", action="store_true", help="Time only Rebuild and no-op Build")
    args = parser.parse_args()
    if args.rounds < 3 or not ANALYZER.is_file():
        parser.error("Build Compiler in Release first, then use at least 3 rounds")
    compiler = ANALYZER.read_bytes()
    for cohort in args.cohort:
        measure(args.source.resolve(), cohort, args.rounds, args.shared, args.skip_touch)
        if compiler != ANALYZER.read_bytes():
            raise RuntimeError("Compiler changed during measurement")
