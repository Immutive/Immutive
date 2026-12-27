"""Verify analyzer contracts on both runtimes and consume one exact package."""
import argparse
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "src/Immutive.Immutability"
CONTRACT_GROUPS = [
    (15, 11), (5, 3), (2, 0), (3, 1), (8, 0), (2, 1), (1, 0),
    # Framework collections, nested arguments, shadow types, declarations, external references,
    # compilation isolation, depth and distinct-type limits.
    (32, 19), (9, 8), (1, 1), (12, 10), (12, 11), (1, 1), (4, 3), (14, 1),
    (2, 2), (6, 5), (1, 1),  # Expanding generics, aliased collections and a same-name substitute.
    (7, 5),  # Member paths, partial declarations and the documented repair.
]


def run(root, *cmd):
    proc = subprocess.run(cmd, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if proc.returncode:
        print(proc.stdout, flush=True)
        proc.check_returncode()
    return proc.stdout.strip()


def git(root, *cmd):
    return run(root, "git", *cmd)


def contracts(root, framework):
    log = run(root, "dotnet", "run", "--project", "tests/Contracts", "--no-restore",
              "-c", "Release", "-f", framework)
    return verify_output(log)


def verify_output(log):
    results = re.findall(r"^PASS ([0-9.]+) types=(\d+) diagnostics=(\d+)", log, re.M)
    if [(int(n), int(c)) for _, n, c in results] != CONTRACT_GROUPS:
        raise RuntimeError(log)
    return results[0][0]


def pack(root, folder):
    stamp = git(root, "log", "-1", "--pretty=%ct")
    run(root, "dotnet", "pack", PROJECT, "-c", "Release", "--no-restore", "-o", str(folder),
        "-p:DeterministicTimestamp=" + stamp)


def check(release_packages=None):
    run(ROOT, "dotnet", "restore", "tests/Contracts")
    for framework in ("net10.0", "net11.0"):
        print("PASS contracts", contracts(ROOT, framework), flush=True)
    if release_packages is not None and sys.platform == "linux":
        return  # Both consumers already verified this exact file in the Linux release job.
    with TemporaryDirectory() as directory:
        feed = release_packages or Path(directory) / "feed"
        if release_packages is None:
            pack(ROOT, feed)
        subprocess.run([sys.executable, "eng/verify_package.py", feed, git(ROOT, "rev-parse", "HEAD"),
                        Path(directory) / "quality.json"], cwd=ROOT, check=True)

        if release_packages is None and sys.platform == "linux":
            import os
            import shutil
            host = Path(directory) / "host"
            shutil.copytree(ROOT / "experiments/hosts/editor", host)
            env = dict(os.environ, DOTNET_PROCESSOR_COUNT="1", UseSharedCompilation="false", MSBUILDDISABLENODEREUSE="1")
            subprocess.run(["dotnet","new","globaljson","--sdk-version","11.0.101","--roll-forward","disable"],cwd=host,env=env,check=True)
            subprocess.run(["dotnet","run","-c","Release","--",str(next(feed.glob("*.nupkg"))),"--foreground"],cwd=host,env=env,check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-packages", type=Path)
    check(parser.parse_args().release_packages)
