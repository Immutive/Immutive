#!/usr/bin/env python3
"""Reproducible semantic smoke, focused BenchmarkDotNet runs and retention data."""

import argparse
import datetime
import json
import os
from pathlib import Path
import platform
import shlex
import subprocess


ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "artifacts" / "benchmarks"
DOTNET = os.environ.get("DOTNET_EXE", "dotnet")
QUICK = ROOT / "benchmarks" / "Immutive.ValueCollections.Benchmarks"
BDN = ROOT / "benchmarks" / "Immutive.ValueCollections.BenchmarkDotNet"
PROFILES = {
    "analysis": ["*AnalysisSnapshotBenchmarks*"],
    "core": ["*DictionaryBuilderBenchmarks*"],
    "construction": ["*ConstructionBenchmarks*"] + [
        f"*{kind}Benchmarks.{method}"
        for kind in ("Array", "List")
        for method in ("StandardDirect", "ValueDirect", "ValueFromInputBuilder")
    ],
    "read": ["*LookupBenchmarks*", "*EnumerationBenchmarks*", "*ArrayBenchmarks.*Index", "*ListBenchmarks.*Index"],
    "update": ["*UpdateBenchmarks*", "*BuilderBenchmarks*", "*ArrayBenchmarks.*Snapshot", "*ListBenchmarks.*Snapshot"],
    "equality": ["*.EqualityBenchmarks.*", "*.OrderedEqualityBenchmarks.*"],
    "first-use": ["*FirstUseBenchmarks*"],
    "specialized": ["*StackQueueBenchmarks*", "*Specialized*Benchmarks*"],
    "ordered": ["*Ordered*Benchmarks*"],
    "competitive-dictionary": ["*CompetitiveDictionaryBenchmarks*", "*CompetitiveDictionaryEqualityBenchmarks*"],
    "competitive-sequence": ["*CompetitiveSequenceBenchmarks*"],
    "competitive-set": ["*CompetitiveSetBenchmarks*"],
    "equality-paths": ["*ArrayEqualityPathBenchmarks*"],
    "ownership": ["*OwnershipConstructionBenchmarks*", "*OwnershipBuilderBenchmarks*"],
    "all": ["*"],
}


def run(command, log):
    command = [str(arg) for arg in command]
    print("+ " + shlex.join(command), flush=True)
    with log.open("w", encoding="utf-8") as output:
        with subprocess.Popen(command, cwd=ROOT, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as process:
            assert process.stdout is not None
            for line in process.stdout:
                print(line, end="", flush=True)
                output.write(line)
            code = process.wait()
    if code:
        raise subprocess.CalledProcessError(code, command)


def build(project, label):
    run([DOTNET, "build", project / (project.name + ".csproj"), "-c", "Release", "--nologo"], OUT / f"{label}-build.log")
    if project == BDN:
        assets = json.loads((BDN / "obj" / "project.assets.json").read_text(encoding="utf-8"))
        (OUT / "dependencies.json").write_text(json.dumps({
            "target": "net10.0", "libraries": sorted(assets["libraries"]),
            "direct": assets["project"]["frameworks"]["net10.0"]["dependencies"],
        }, indent=2) + "\n", encoding="utf-8")


def assembly(project):
    return project / "bin" / "Release" / "net10.0" / (project.name + ".dll")


def context(args):
    OUT.mkdir(parents=True, exist_ok=True)
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    dirty = bool(subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True).strip())
    metadata = {
        "commit": commit,
        "worktreeDirty": dirty,
        "timestampUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "host": platform.platform(),
        "mode": args.mode,
        "profile": args.profile,
        "job": args.job,
        "githubRunId": os.environ.get("GITHUB_RUN_ID"),
        "githubRunAttempt": os.environ.get("GITHUB_RUN_ATTEMPT"),
        "limits": "Hosted runner measurements are observations, not regression thresholds. Dry results validate execution only.",
    }
    (OUT / f"context-{args.mode}.json").write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
    run([DOTNET, "--info"], OUT / f"dotnet-{args.mode}.log")


def smoke():
    build(QUICK, "smoke-workloads")
    run([DOTNET, assembly(QUICK), "--smoke"], OUT / "workload-smoke.log")
    build(BDN, "smoke-bdn")
    run([DOTNET, assembly(BDN), "--competition-smoke"], OUT / "competition-smoke.log")
    run([DOTNET, assembly(BDN), "--list", "flat"], OUT / "benchmark-methods.txt")
    run([DOTNET, assembly(BDN), "--filter", "*PipelineSmokeBenchmarks*", "--job", "Dry",
         "--artifacts", OUT / "dry", "--exporters", "json"], OUT / "bdn-smoke.log")


def measure(args):
    build(BDN, "measurement")
    command = [DOTNET, assembly(BDN), "--filter", *PROFILES[args.profile],
               "--artifacts", OUT / "measurement" / args.profile, "--exporters", "json"]
    if args.job != "default":
        command.extend(["--job", args.job])
    run(command, OUT / f"measure-{args.profile}.log")
    if args.profile == "ownership":
        # Distinct mutable sources are consumed once. Do not time tiny ownership
        # transfers with iteration setup or repeatedly adopt an escaped alias.
        path = OUT / "ownership-allocation.json"
        run([DOTNET, assembly(BDN), "--ownership-allocation"], path)
        result = json.loads(path.read_text(encoding="utf-8"))
        if len(result["results"]) != 12:
            raise RuntimeError("Ownership allocation probe did not report all size/type/path conditions.")


def retained(profile):
    if profile == "analysis":
        analysis_retained()
        return
    if profile.startswith("competitive-"):
        competitive_retained(profile)
        return
    build(QUICK, "retention")
    destination = OUT / "retained"
    destination.mkdir(parents=True, exist_ok=True)
    results = []
    # Fresh process per implementation/store/root policy; five samples per case.
    stores = ("Ordered", "SortedArray") if profile == "ordered" else ("PersistentHash", "Hash", "Frozen")
    for storage in stores:
        implementations = ("Value",) if storage == "SortedArray" else ("Standard", "Value")
        for implementation in implementations:
            for keep in ("latest", "all"):
                command = [DOTNET, assembly(QUICK), "--retained", "--storage", storage,
                           "--implementation", implementation, "--keep", keep,
                           "--size", "4096", "--updates", "64", "--rounds", "5"]
                path = destination / f"{storage}-{implementation}-{keep}.json"
                print(f"Retained snapshots: {storage}/{implementation}/{keep}", flush=True)
                with path.open("w", encoding="utf-8") as output:
                    subprocess.run([str(x) for x in command], cwd=ROOT, text=True, stdout=output, check=True)
                result = json.loads(path.read_text(encoding="utf-8"))
                print("Median retained bytes:", result["medianLiveManagedBytesDelta"], flush=True)
                results.append(result)
    (destination / "summary.json").write_text(json.dumps(results, indent=2) + "\n", encoding="utf-8")


def analysis_retained():
    build(BDN, "analysis-retention")
    destination = OUT / "retained" / "analysis"
    destination.mkdir(parents=True, exist_ok=True)
    results = []
    for storage in ("persistent", "hash"):
        for keep in ("latest", "all"):
            command = [DOTNET, assembly(BDN), "--analysis-retained", storage, keep]
            with (destination / f"{storage}-{keep}.json").open("w", encoding="utf-8") as output:
                subprocess.run([str(x) for x in command], cwd=ROOT, text=True, stdout=output, check=True)
            result = json.loads((destination / f"{storage}-{keep}.json").read_text(encoding="utf-8"))
            print(f"Analysis retention {storage}/{keep}: {result['medianLiveManagedBytesDelta']}", flush=True)
            results.append(result)
    (destination / "summary.json").write_text(json.dumps(results, indent=2) + "\n", encoding="utf-8")


def competitive_retained(profile):
    if profile != "competitive-dictionary":
        raise ValueError("Competitive retention currently covers dictionaries; select competitive-dictionary.")
    build(BDN, "competitive-retention")
    destination = OUT / "retained" / "competitive"
    destination.mkdir(parents=True, exist_ok=True)
    results = []
    for implementation in ("BclImmutable", "BclFrozen", "ValuePersistent", "ValueHash", "Badeend", "ImTools", "Trees"):
        for keep in ("latest", "all"):
            command = [DOTNET, assembly(BDN), "--competition-retained", "--implementation", implementation,
                       "--keep", keep, "--size", "4096", "--updates", "64", "--rounds", "5"]
            path = destination / f"{implementation}-{keep}.json"
            print(f"Competitive retained snapshots: {implementation}/{keep}", flush=True)
            with path.open("w", encoding="utf-8") as output:
                subprocess.run([str(x) for x in command], cwd=ROOT, text=True, stdout=output, check=True)
            results.append(json.loads(path.read_text(encoding="utf-8")))
    (destination / "summary.json").write_text(json.dumps(results, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("smoke", "measure", "retained"))
    parser.add_argument("--profile", choices=tuple(PROFILES), default="core")
    parser.add_argument("--job", choices=("short", "default"), default="short")
    args = parser.parse_args()
    context(args)
    if args.mode == "smoke":
        smoke()
    elif args.mode == "measure":
        measure(args)
    else:
        retained(args.profile)


if __name__ == "__main__":
    main()
