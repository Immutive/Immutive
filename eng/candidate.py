"""Compare layouts without publishing anything. All split commits are local to the runner."""
from pathlib import Path
import json
import os
import platform
import re
import statistics
import subprocess
import sys
import tempfile
import time
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
FIRST = os.environ.get("FIRST_LAYOUT", "mono")
if FIRST not in ("mono", "split"):
    raise ValueError("Unknown first layout")
PRODUCT = "products/Immutability"
PROJECT = "src/Immutive.Immutability"
PACKAGE = "Immutive.Immutability"
VERSION = ET.parse(ROOT / PRODUCT / "Directory.Build.props").findtext("PropertyGroup/Version")
CONTRACT_GROUPS = [
    (15, 11), (5, 3), (2, 0), (3, 1), (8, 0), (2, 1), (1, 0),
    # Framework collections, nested arguments, shadow types, declarations, external references,
    # compilation isolation, depth and distinct-type limits.
    (32, 19), (9, 8), (1, 1), (12, 10), (12, 11), (1, 1), (3, 2), (14, 1),
]


def run(root, *cmd):
    proc = subprocess.run(cmd, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if proc.returncode:
        print(proc.stdout, flush=True)
        proc.check_returncode()
    return proc.stdout.strip()


def git(root, *cmd):
    return run(root, "git", *cmd)


def checkout(directory, tree=None):
    git(ROOT, "clone", "--local", "--no-checkout", str(ROOT), str(directory))
    sha = git(ROOT, "rev-parse", "HEAD")
    if tree is not None:
        date = git(ROOT, "log", "-1", "--pretty=%cI")
        sha = subprocess.check_output(
            ["git", "-c", "user.name=Trial", "-c", "user.email=trial@example.invalid",
             "commit-tree", tree, "-m", "Synthetic standalone product for layout measurement"],
            env=dict(os.environ, GIT_AUTHOR_DATE=date, GIT_COMMITTER_DATE=date),
            cwd=directory, text=True).strip()
    git(directory, "remote", "set-url", "origin", "https://github.com/Immutive/Immutive.git")
    git(directory, "checkout", "-q", "--detach", sha)
    if tree is None:
        return directory / PRODUCT
    if git(directory, "rev-parse", "HEAD^{tree}") != tree:
        raise RuntimeError("Mismatched product tree")
    return directory


def contracts(root, framework):
    log = run(root, "dotnet", "run", "--project", "tests/Contracts", "--no-restore",
              "-c", "Release", "-f", framework)
    results = re.findall(r"^PASS ([0-9.]+) types=(\d+) diagnostics=(\d+)", log, re.M)
    if [(int(n), int(c)) for _, n, c in results] != CONTRACT_GROUPS:
        raise RuntimeError(log)
    return results[0][0]


def pack(root, folder):
    stamp = git(root, "log", "-1", "--pretty=%ct")
    run(root, "dotnet", "pack", PROJECT, "-c", "Release", "--no-restore", "-o", str(folder),
        "-p:DeterministicTimestamp=" + stamp)


def candidate(layout, root, work, tree):
    sha = git(root, "rev-parse", "HEAD")
    feed = work / ("feed-" + layout)
    report = work / (layout + ".json")
    start = time.perf_counter()
    runtimes = [contracts(root, tfm) for tfm in ("net10.0", "net11.0")]
    pack(root, feed)
    packed = time.perf_counter()
    result = run(root, sys.executable, "eng/verify_package.py", str(feed), sha, str(report))
    verified = time.perf_counter()
    data = json.loads(report.read_text())
    if not data["passed"] or data["id"] != PACKAGE or data["version"] != VERSION:
        raise RuntimeError(result)
    data.update(timestamp=git(root, "log", "-1", "--pretty=%ct"), stage="candidate", layout=layout, first=FIRST, synthetic_commit=layout == "split",
                source_commit=git(ROOT, "rev-parse", "HEAD"), product_tree=tree,
                package_bytes=next(feed.glob("*.nupkg")).stat().st_size,
                os=platform.system(), contract_runtimes=runtimes,
                contracts_per_runtime=sum(n for n, _ in CONTRACT_GROUPS),
                run_id=os.environ.get("GITHUB_RUN_ID"), coverage=None,
                exclusions=["registry", "IDE", "Windows", "AOT", "published compatibility", "line/branch coverage"],
                contracts_and_pack_s=round(packed-start,4), package_gate_s=round(verified-packed,4))
    print("CANDIDATE", json.dumps(data, separators=(",",":")), flush=True)
    return data


def benchmark(roots, work):
    # Alternate order and trigger a real incremental compiler invocation without changing semantics.
    samples = {key: [] for key in roots}
    order = list(roots)
    for n in range(4):
        for key in (order if n % 2 == 0 else reversed(order)):
            root = roots[key]
            source = root / PROJECT / "ImmutabilityAnalyzer.cs"
            original = source.read_bytes()
            try:
                source.write_bytes(original + f"\n// paired sample {n}\n".encode())
                started = time.perf_counter()
                pack(root, work / f"benchmark-{key}-{n}")
                packed = time.perf_counter()
                contracts(root, "net10.0")
                ended = time.perf_counter()
                samples[key].append([round(packed-started,4), round(ended-packed,4),round(ended-started,4)])
            finally:
                source.write_bytes(original)
    return samples


def main():
    tree = git(ROOT, "rev-parse", "HEAD:" + PRODUCT)
    with tempfile.TemporaryDirectory() as temp:
        work = Path(temp)
        roots = {"mono": checkout(work / "mono"), "split": checkout(work / "solo", tree)}
        if FIRST == "split":
            roots = dict(reversed(list(roots.items())))
        for root in roots.values():
            if git(root, "status", "--porcelain", "--untracked-files=no"):
                raise ValueError("Only a clean checkout is supported")
            run(root, "dotnet", "restore", "tests/Contracts")
            run(root, "dotnet", "build", "tests/Contracts", "--no-restore", "-c", "Release")
        reports = {key: candidate(key, root, work, tree) for key, root in roots.items()}
        if reports["mono"]["sdks"] != reports["split"]["sdks"]:
            raise ValueError("Compiler results differ")
        samples = benchmark(roots, work)
        output = ROOT / "artifacts" / PACKAGE / VERSION
        output.mkdir(parents=True, exist_ok=True)
        for key, root in roots.items():
            git(root, "diff", "--exit-code")
            data = reports[key]
            data.update(samples_pack_test_total_s=samples[key],
                        median_total_s=statistics.median(row[2] for row in samples[key]))
            (output / (key + ".quality.json")).write_text(json.dumps(data, indent=2) + "\n")
        print("PAIRS", json.dumps(samples), flush=True)


if __name__ == "__main__":
    main()
