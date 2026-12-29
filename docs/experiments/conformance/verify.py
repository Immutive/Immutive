"""Rebuild the fixed inputs, regenerate, then introduce one defect at a time."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from mutations import inject

parser = argparse.ArgumentParser()
parser.add_argument("--output", type=Path, help="new directory for logs and CSVs")
parser.add_argument("--measure", action="store_true")
parser.add_argument("--cpu", type=int, help="pin benchmark on Linux")
opt = parser.parse_args()
source = Path(__file__).resolve().parent
os.environ.update(DOTNET_TieredCompilation="0", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")


def check(condition, reason):
    if not condition:
        raise SystemExit(reason)


def build(root, project):
    subprocess.run(["dotnet", "build", project, "-c", "Release"], cwd=root, check=True)


def run(root, project, *args):
    pin = ["taskset", "-c", str(opt.cpu)] if args == ("bench",) and opt.cpu is not None else []
    cmd = pin + ["dotnet", f"{project}/bin/Release/net10.0/{project}.dll", *args]
    return subprocess.check_output(cmd, cwd=root, text=True)


with tempfile.TemporaryDirectory() as tmp:
    out = opt.output.resolve() if opt.output else Path(tmp) / "results"
    out.mkdir(parents=True, exist_ok=False)
    clean = Path(tmp) / "clean"
    for folder in ["Order", "Select", "Generator", "Check", "Frozen"]:
        shutil.copytree(source / folder, clean / folder, ignore=shutil.ignore_patterns("obj", "bin"))
    shutil.copy(source / "NuGet.Config", clean)
    # File contents matter, even if public signatures stayed the same.
    for entry in (source / "freeze.sha256").read_text().splitlines():
        digest, name = entry.split("  ", 1)
        check(hashlib.sha256((clean / name).read_bytes()).hexdigest() == digest, f"changed input: {name}")

    build(clean, "Select")
    fresh = Path(tmp) / "fresh"
    report = run(clean, "Select", str(fresh))
    for f in ["Tests.g.cs", "index.tsv"]:
        check((fresh / f).read_bytes() == (clean / "Frozen" / f).read_bytes(), f"regeneration differs: {f}")
    print(report, end="")
    (out / "selection.txt").write_text(report)
    build(clean, "Check")
    baseline = run(clean, "Check") + run(clean, "Check", "verify")
    print(baseline, end="")
    (out / "baseline.txt").write_text(baseline)

    altered = Path(tmp) / "after"
    shutil.copytree(clean, altered, ignore=shutil.ignore_patterns("obj", "bin"))
    inject(altered / "Order")
    build(altered, "Check")
    results = run(altered, "Check", "evaluate")
    check(results.endswith("repaired PASS\n"), "evaluation incomplete")
    print(results, end="")
    (out / "evaluation.txt").write_text(results)
    if opt.measure:
        for i in range(1, 4):
            (out / f"time{i}.csv").write_text(run(clean, "Check", "bench"))
        subprocess.run([sys.executable, "-B", source / "summarize.py", out], check=True)
    print("PASS")
