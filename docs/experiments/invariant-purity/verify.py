"""Compare both consumers against the same inputs, with clean package caches."""
import json
import os
from pathlib import Path
import shutil
from statistics import median
import subprocess
from tempfile import TemporaryDirectory
from time import perf_counter

HERE = Path(__file__).resolve().parent
PRODUCTS = HERE.parents[2] / "products"
ARMS = ("invariants", "with-purity")
EXPECTED = {"count": 1945, "accepted": 160, "divide": 324, "quotient": 1, "product": 396,
            "lostDiscount": 361, "wrapped": 180}


def run(folder, *args, env=None):
    proc = subprocess.run(["dotnet", *args], cwd=folder, text=True, env=env,
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if proc.returncode:
        raise RuntimeError(proc.stdout)
    return proc.stdout.strip()


def prepare(root):
    shutil.copy(PRODUCTS / "Purity/global.json", root)
    print("SDK", run(root, "--version"), flush=True)
    for project in ("StructuralView/src/Immutive.Invariants", "Purity/src/Immutive.Purity"):
        run(root, "pack", PRODUCTS / project, "-c", "Release", "--artifacts-path", root / "build",
            "-o", root / "feed")
    for arm in ARMS:
        target = root / arm
        target.mkdir()
        for name in ("Probe.csproj", "Program.cs"):
            shutil.copy(HERE / name, target)
        rules = (HERE / "Rules.cs").read_text(encoding="utf-8")
        if arm == "invariants":
            rules = rules.replace("using Immutive.Purity;", "").replace(", Pure]", "]").replace("[Pure]", "")
        (target / "Rules.cs").write_text(rules, encoding="utf-8")
        run(target, "restore", "--source", root / "feed", "-p:NuGetAudit=false", flag(arm), env=environment(target))


def flag(arm):
    return "-p:UsePurity=" + ("true" if arm == "with-purity" else "false")


def environment(target):
    return dict(os.environ, NUGET_PACKAGES=str(target.parent / ("packages-" + target.name)),
                DOTNET_TieredCompilation="0")


def sample(target):
    env = environment(target)
    start = perf_counter()
    run(target, "build", "--no-restore", "--no-incremental", "-c", "Release", flag(target.name),
        "-p:UseSharedCompilation=false", env=env)
    elapsed = perf_counter() - start

    report, = json.loads((target / "compiler.sarif").read_text(encoding="utf-8-sig"))["runs"]
    actual = []
    for item in report["results"]:
        if item["level"] in ("warning", "error"):
            raise ValueError(item)
        if item["ruleId"].startswith(("PURE", "INV")):
            actual.append((item["ruleId"], item["level"], item["message"].split()[0]))
    expected = [("PURE002", "note", name) for name in ("After.Unit", "Before.Total", "Before.Unit")]
    if sorted(actual) != (expected if target.name == "with-purity" else []):
        raise ValueError(actual)
    result = json.loads(run(target, "bin/Release/net10.0/Probe.dll", env=env))
    ns, allocation = result.pop("ns"), result.pop("allocation")
    if result != EXPECTED:
        raise ValueError(result)
    return [round(elapsed, 3), round(ns, 2), allocation]


def main():
    with TemporaryDirectory() as temp:
        root = Path(temp)
        prepare(root)
        for arm in ARMS:
            sample(root / arm)  # warm-up, excluded
        print("PASS", EXPECTED, flush=True)
        print("arm, rebuild s, TryCreate ns/call, allocated B/call", flush=True)
        rows = {arm: [] for arm in ARMS}
        for i in range(4):
            for arm in (ARMS if i % 2 == 0 else reversed(ARMS)):
                result = sample(root / arm)
                rows[arm].append(result)
                print(arm, *result, flush=True)
        for arm, values in rows.items():
            print("median", arm, *map(median, zip(*values)))


if __name__ == "__main__":
    main()
