"""Time separate app processes, then compare the original uninstrumented app DLLs."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
from shutil import copytree
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory
from time import perf_counter

from builds import HERE, environment, prev

sys.path.insert(0, str(HERE.parents[1] / "apps"))
import apps

LIMIT = 4096
MODES = ("previous", "normal", "inputs", "explore", "both")
# Each method appears twice in each position. Reverse the first five orders as well.
CYCLE = [tuple((m + offset) % 5 for m in (0, 1, 4, 2, 3)) for offset in range(5)]
ORDERS = [*CYCLE, *(row[::-1] for row in CYCLE)]
CASES = {apps.CONFIG: ("Budget", ("sum", "fitted")), apps.ORDERS: ("Allocation", ("strict", "fixed"))}


def run(cwd, *args, recording=None):
    env = os.environ.copy()
    if recording:
        env["IMMUTIVE_INPUTS"] = str(recording)
    start = perf_counter()
    result = subprocess.run(["dotnet", *args], cwd=cwd, env=env, capture_output=True,
                            text=True, timeout=180)
    elapsed = (perf_counter() - start) * 1000
    return elapsed, result


def recorded(folder):
    files = list(folder.glob("*.jsonl"))
    lines = [row for path in files for row in path.read_bytes().splitlines()]
    prev.need(lines, "No recorded inputs")
    unique = {json.dumps(json.loads(row), sort_keys=True) for row in lines}
    return len(files), len(lines), len(unique), sum(p.stat().st_size for p in files)


def checks(temp, app, clean, capture):
    # Each check runs in a separate process, with a new capture path each time.
    results, sizes = [], []
    expected = None
    for i in range(5):
        destination = temp / f"inputs{i}"
        times = {}
        for j in ((0, 1) if i % 2 else (1, 0)):
            where = capture if j else clean
            times[j], run_result = run(where, app + ".dll", "--check", recording=destination if j else None)
            prev.need(run_result.returncode == 0 and not run_result.stderr, (run_result.stdout, run_result.stderr))
            message = run_result.stdout.strip()
            if expected is None:
                expected = message
            prev.need(message and message == expected, "Different check output")
        if i:
            results.append((times[0], times[1]))
            sizes.append(recorded(destination))
    print("checks", expected)
    print("files / lines / distinct JSON / bytes", sorted(set(sizes)))
    prev.paired("checks normal/capture", results)
    return temp / "inputs1"


def command(temp, tool, dll, variant, model, options):
    elapsed, result = run(temp, tool, dll, variant, model, "--limit", str(LIMIT), *options)
    summary = re.search(r"Sampled (\d+) inputs; (\d+) differences;", result.stdout)
    prev.need(summary and not result.stderr, (result.stdout, result.stderr))
    sampled, different = map(int, summary.groups())
    expected = 1 if different else 2 if "Sample limit reached" in result.stdout else 0
    prev.need(0 < sampled <= LIMIT and result.returncode == expected, "Unexpected sample summary or exit code")
    if variant.parent.name == "fixed":
        prev.need(not different, "False difference for fixed control")
    return elapsed, (result.returncode, sampled, different)


def benchmark(temp, tools, original, variant, model, inputs):
    options = [(), (), ("--inputs", inputs), ("--explore",), ("--inputs", inputs, "--explore")]
    results = []
    expected = {}
    for k, order in enumerate([ORDERS[0], *ORDERS]):
        times = {}
        for j in order:
            times[j], observed = command(temp, tools[0 if j == 0 else 1], original, variant, model, options[j])
            prev.need(expected.setdefault(j, observed) == observed, "Non-repeatable output")
        if k:
            results.append(times)
    for j, label in enumerate(MODES):
        times = [r[j] for r in results]
        deltas = [r[j] - r[0] for r in results]
        print(label, "exit/sampled/different", *expected[j], "ms", *(f"{x:.1f}" for x in times),
              f"| median {median(times):.1f} | paired vs previous "
              f"{min(deltas):+.1f} {median(deltas):+.1f} {max(deltas):+.1f}")


def verify_snapshot(repo, root):
    relative = Path("products/StructuralView/src/Immutive.Invariants.Generator")
    def source(where):
        return {f.name: f.read_bytes() for f in (where / relative).glob("*.cs")}
    files = source(repo)
    prev.need(files and files == source(root), "Stale generator snapshot " + root.name)
    print(root.name, "generator inputs match", len(files), "C# files")


def main(base, current, originals, instrumented, temp):
    print("SDK", prev.dotnet(temp, "--version")[1], "limit", LIMIT)
    verify_snapshot(base, originals)
    verify_snapshot(current, instrumented)
    tools = [apps.compile_tool(temp, label, repo / apps.TOOL)
             for label, repo in (("previous", base), ("normal", current))]
    for app, (name, variants) in CASES.items():
        print(app)
        root = temp / app
        dll = app + ".dll"
        clean = copytree(originals / app / "before", root / "before")
        capture = copytree(instrumented / app / "before", root / "capture")
        for path in (clean, capture):
            print(path.name, "SHA256", sha256((path / dll).read_bytes()).hexdigest())
        inputs = checks(root, app, clean, capture)
        for variant in variants:
            print(variant)
            changed = copytree(originals / app / variant, root / variant)
            benchmark(temp, tools, clean / dll, changed / dll, f"{app}.{name}", inputs)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("clean", type=Path)
    parser.add_argument("capture", type=Path)
    args = parser.parse_args()
    environment()
    with TemporaryDirectory(dir=HERE) as work:
        main(args.baseline.resolve(), args.candidate.resolve(), args.clean.resolve(), args.capture.resolve(), Path(work))
