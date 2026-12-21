"""Build and exercise one local RC. No tags, release requests or registry writes."""
import argparse
import json
import os
from pathlib import Path
import re
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree

import check_aot
from release import git, sha256, validate_commit, validate_tag
from validate import (PACKAGE_ID, ROOT, RUNTIME_PROJECT, SOLUTION, check_baseline, check_consumer,
                      check_repository, check_source_link, inspect_package, require, run)


def check_version(version, current, tags):
    candidate = re.fullmatch(r"([0-9]+\.[0-9]+\.[0-9]+)-rc\.([1-9][0-9]*)", version)
    require(candidate is not None, "Expected X.Y.Z-rc.N with N >= 1.")
    validate_tag("v" + version, version)
    require("v1.0.2" in tags, "Fetch all release tags before preparing an RC.")
    numbers = lambda value: tuple(map(int, value.split(".")))
    target = numbers(candidate[1])
    require(target >= numbers(current.partition("-")[0]), "RC predates the development version.")
    for tag in tags:
        match = re.fullmatch(r"v([0-9]+\.[0-9]+\.[0-9]+)(?:-rc\.([0-9]+))?", tag)
        if match:
            previous = numbers(match[1])
            require(target > previous or
                    (target == previous and match[2] and int(candidate[2]) > int(match[2])),
                    f"RC must follow existing tag {tag}.")


def build(version, output):
    require(not output.exists() and not output.is_symlink(), "RC output must be a new directory.")
    require(git("rev-parse", "--is-shallow-repository") == "false", "Fetch full history and tags.")
    require(not git("status", "--porcelain"), "A clean checkout is required.")
    commit = git("rev-parse", "--verify", "HEAD")
    validate_commit(commit)
    check_version(version, check_repository(), git("tag", "--list", "v*").splitlines())
    baseline = ROOT / "artifacts/stable-baseline" / f"{PACKAGE_ID}.{check_aot.VERSION}.nupkg"
    require(baseline.is_file() and sha256(baseline) == check_aot.SHA256,
            "Place the verified v1.0.0 GitHub Release package in artifacts/stable-baseline.")
    with TemporaryDirectory(prefix="vc-rc-") as temporary:
        work = Path(temporary)
        feed = work / "feed"
        feed.mkdir()
        settings = ["-c", "Release", "-m:1", "-nr:false", "-warnaserror", f"-p:Version={version}"]
        run("dotnet", "build", str(SOLUTION), *settings)
        run("dotnet", "test", str(SOLUTION), *settings, "--no-build", "--no-restore",
            "--results-directory", str(work), "--logger", "trx;LogFileName=tests.trx")
        counters = ElementTree.parse(work / "tests.trx").find(".//{*}Counters")
        require(counters is not None and int(counters.get("total", "0")) > 0 and
                counters.get("total") == counters.get("passed"), "Missing or unsuccessful test cases.")
        run("dotnet", "pack", str(RUNTIME_PROJECT), *settings, "--no-build", "--no-restore",
            "-o", str(feed), f"-p:PackageReadmePython={sys.executable}")
        package = feed / f"{PACKAGE_ID}.{version}.nupkg"
        require(list(feed.iterdir()) == [package] and not package.is_symlink(), "Unexpected RC files.")
        digest = sha256(package)
        require(check_source_link(inspect_package(package, version)) == commit, "Wrong RC commit.")
        run("dotnet", "run", "--file", str(ROOT / "eng/check_debug_symbols.cs"), "--", str(package), commit)
        check_baseline(package, baseline, None)
        check_consumer(version, feed, expected_package=package)
        # Only the package checks above have passed. This is not a release verification report.
        identity = work / "package-check.json"
        identity.write_text(json.dumps(dict(status="passed", package=PACKAGE_ID, version=version,
                                            commit=commit, package_sha256=digest)), encoding="utf-8")
        check_aot.verify(feed, identity, "linux-x64")
        require(git("rev-parse", "--verify", "HEAD") == commit and not git("status", "--porcelain"),
                "Source changed while checking the RC.")
        require(sha256(package) == digest, "RC changed during verification.")
        output.mkdir(parents=True, exist_ok=False)
        destination = output / package.name
        with destination.open("xb") as stream:
            stream.write(package.read_bytes())
        require(sha256(destination) == digest, "RC output digest mismatch.")
    print(f"Local Linux RC {version} at {commit}: SHA-256 {digest}. No publication or Windows guarantee.")
    if path := os.environ.get("GITHUB_OUTPUT"):
        with open(path, "a", encoding="utf-8") as stream:
            print(f"sha256={digest}", file=stream)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("version")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    build(args.version, args.output.absolute())
