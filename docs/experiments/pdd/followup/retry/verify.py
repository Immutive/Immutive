"""python3 -B verify.py [--measure]. The build and generated sources are temporary."""
import argparse
import os
from pathlib import Path
import shutil
from statistics import median
import subprocess
from tempfile import TemporaryDirectory
from time import perf_counter
from timeit import repeat

from tables import HERE, load, generate
from recheck import trials


def cost(f):
    return median(repeat(f, number=500, repeat=5)) * 1e6 / 500


def measure(exe, cwd):
    results = {}
    for seed in range(5):
        csv = subprocess.check_output([*exe, str(seed)], cwd=cwd, text=True, timeout=45)
        for line in csv.splitlines():
            kind, batch, method, ns, allocated = line.split(",")
            key = (int(kind), int(method), seed, int(batch))
            if key in results:
                raise ValueError("Repeated measurement")
            results[key] = (float(ns), int(allocated))
    if len(results) != 2 * 4 * 12 * 5:
        raise ValueError("Incomplete measurement")
    print("ns / request (3 transitions), 5 process medians, median, paired ratio vs manual, max B / 102400 requests")
    for kind, workload in enumerate(("print", "mixed")):
        for i, method in enumerate(("manual", "lookup", "generated", "grouped")):
            keys = [(kind, i, s, b) for s in range(5) for b in range(12)]
            medians = [median(results[k][0] for k in keys if k[2] == s) for s in range(5)]
            ratio = median(results[k][0] / results[kind, 0, k[2], k[3]][0] for k in keys)
            print(workload, method, *(f"{n:.2f}" for n in medians), f"{median(medians):.2f}",
                  f"{ratio:.3f}", max(results[k][1] for k in keys))


def main(timing):
    data = load()
    source = generate(data)
    print("SDK", subprocess.check_output(["dotnet", "--version"], cwd=HERE, text=True).strip(),
          "tiered=off, generated source bytes", len(source.encode()))
    with TemporaryDirectory(dir=HERE) as path:
        for file in ("Program.cs", "Probe.csproj"):
            shutil.copy2(HERE / file, path)
        (Path(path) / "Generated.cs").write_text(source, encoding="utf-8")
        start = perf_counter()
        build = subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                                "-p:NuGetAudit=false"], cwd=path, text=True, capture_output=True, timeout=120)
        elapsed = perf_counter() - start
        if build.returncode:
            raise RuntimeError(build.stdout + build.stderr)
        exe = ["dotnet", "bin/Release/net10.0/Probe.dll"]
        print(subprocess.check_output(exe, cwd=path, text=True, timeout=20).strip())
        if timing:
            print(f"generate (no I/O) {cost(lambda: generate(data)):.2f} us; cold project build incl restore {elapsed:.3f} s")
            measure(exe, path)
        # Deliberately break only one generated branch. Lookup and manual remain unchanged.
        prefix, branches = source.split("switch (p)", 1)
        bad = branches.replace("Reply.Skip", "Reply.Apply", 1)
        if bad == branches:
            raise ValueError("mutation missing")
        (Path(path) / "Generated.cs").write_text(prefix + "switch (p)" + bad, encoding="utf-8")
        check = subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                                "--no-restore"], cwd=path, text=True, capture_output=True, timeout=120)
        if check.returncode:
            raise RuntimeError(check.stdout + check.stderr)
        mutated = subprocess.run(exe, cwd=path, text=True, capture_output=True, timeout=20)
        if mutated.returncode != 3 or mutated.stdout.strip() != "Different output: Print, 1, Delivery":
            raise RuntimeError((mutated.returncode, mutated.stdout, mutated.stderr))
        print("mutated branch rejected:", mutated.stdout.strip())
    trials(data, cost if timing else None)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--measure", action="store_true")
    os.environ["DOTNET_TieredCompilation"] = "0"
    main(parser.parse_args().measure)
