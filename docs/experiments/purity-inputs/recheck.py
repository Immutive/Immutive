"""Repeat the two over-budget builds with both workload order and permutation order reversed."""
import argparse
import json
import os
from pathlib import Path
import platform
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path.cwd()))
from eng import compare


def rerun(root, baseline, candidate):
    perf = compare.perf
    perf.setup(root)
    runners, versions = {}, {}
    runners["baseline"], versions["baseline"] = perf.install(root, baseline, "baseline", "1.0.0-beta.4")
    runners["package"], versions["package"] = perf.install(root, candidate)
    sibling = compare.immutable(root)
    original = compare.ORDERS
    try:
        compare.ORDERS = tuple(reversed(original))
        workloads = []
        for size in (None, 8):
            result = compare.measure(root, runners, size, len(original))
            workloads.append(result)
            stats = result["summary"]["elapsed_ns"]
            print(result["name"], {k: round(v["median"], 4) for k, v in stats.items() if "_over_" in k}, flush=True)
    finally:
        compare.ORDERS = original
    for arm, package in (("baseline", baseline), ("package", candidate)):
        if compare.digest(package) != versions[arm]["package_sha256"]:
            raise ValueError("Package changed during measurement")
    return dict(versions=versions, sdk=perf.SDK, os=platform.platform(), processors=4, rounds=len(original),
                legacy=compare.digest(compare.LEGACY / "examples/LegacyOrders/Order.cs"),
                immutability=compare.digest(sibling), workloads=workloads)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("baseline", "candidate", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    if args.output.exists():
        parser.error("Choose an unused output file")
    os.environ.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_NOLOGO="1",
                      DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1",
                      DOTNET_CLI_USE_MSBUILD_SERVER="0")
    with TemporaryDirectory() as scratch:
        data = rerun(Path(scratch), args.baseline.resolve(), args.candidate.resolve())
    with args.output.open("x", encoding="utf-8") as output:
        output.write(json.dumps(data, indent=2) + "\n")
