"""Verify the Linux candidate on Windows or exercise a separate local build. Nothing is published."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
import sys
from tempfile import TemporaryDirectory
from time import monotonic
from xml.etree import ElementTree as ET
from zipfile import ZipFile

if __package__:
    from . import packages, route
else:
    import packages
    import route

sys.path.insert(0, str(packages.VC / "eng"))
import check_aot
import validate
import validate_legacy as legacy

ID = validate.PACKAGE_ID
OUT = validate.ARTIFACTS
require = route.require


def inspect(feed, version, commit):
    result = route.candidate(route.manifest(), route.VC, version, feed, commit)
    filename = f"{ID}.{version}.nupkg"
    package = feed / filename
    with ZipFile(package) as archive:
        spec = ET.fromstring(archive.read(ID + ".nuspec"))
        validate.verify_readmes(archive, spec.findtext("{*}metadata/{*}readme"), commit)
        for file in ("LICENSE", "NOTICE"):
            require(archive.read(file) == (packages.VC / file).read_bytes(), f"Mismatch: {file}")
        for asset in (f"lib/netstandard2.0/{ID}.dll", f"analyzers/dotnet/cs/{ID}.Analyzers.dll"):
            require(archive.read(asset).startswith(b"MZ"), asset)
    return package, result["sha256"][filename]


def exercise(folder, record, shared):
    version = validate.check_repository()
    commit = packages.head()
    feed = folder / "feed"
    feed.mkdir()
    if shared:
        from vc_hashes import verify_input
        source = verify_input(shared, commit, version)
        shutil.copyfile(source, feed / source.name)
    else:
        validate.run("dotnet", "pack", str(validate.RUNTIME_PROJECT), "-c", "Release", "-o", str(feed),
                     "-warnaserror", f"-p:RepositoryUrl={route.REPOSITORY}", f"-p:PackageReadmePython={sys.executable}")
    package, digest = inspect(feed, version, commit)
    if shared:
        require(digest == sha256(source.read_bytes()).hexdigest(), "Transfer changed package")
        print("PASS Linux candidate on Windows, input SHA-256", digest)
    record.update(version=version, commit=commit, package_sha256=digest)
    print("Windows candidate", ID, version, commit, digest, flush=True)
    # The upstream Framework verifier maps only this ID to its fixed local artifacts directory.
    # Keep that feed empty before and after the run. Never replace a pre-existing package.
    require(not any(OUT.rglob("*.nupkg")), "Use a clean product artifacts directory")
    destination = OUT / package.name
    with destination.open("xb") as stream:
        with package.open("rb") as source:
            shutil.copyfileobj(source, stream)
    try:
        record["step"] = "Roslyn 4.8, net472 compile and net48 consumer"
        with TemporaryDirectory() as work:
            record["consumer"] = legacy.check_minimum_host_consumer(version, destination, Path(work))
        record["step"] = "net48 contracts"
        with TemporaryDirectory() as work:
            record["tests"] = legacy.run_framework_contracts(version, destination, Path(work))
        counters = record["tests"]["counters"]
        require(int(counters["passed"]) == int(counters["total"]) > 0, "Incomplete Framework execution")
        record["step"] = "net10.0 package consumer"
        validate.check_consumer(version, feed, expected_package=package)
        require(sha256(destination.read_bytes()).hexdigest() == digest, "The Framework input changed")
        record["net10_consumer"] = "passed"
    finally:
        destination.unlink(missing_ok=True)
    # Give the upstream AOT checker only the identity and completed consumer results.
    evidence = folder / "consumers.json"
    evidence.write_text(json.dumps(dict(record, status="passed")), encoding="utf-8")
    record["step"] = "Windows trimming and Native AOT"
    check_aot.verify(feed, evidence, "win-x64")
    record["win_x64_trim_and_aot"] = "passed"
    from vc_hashes import write
    require(sha256(package.read_bytes()).hexdigest() == digest, "Package changed during tests")
    write(feed, OUT / "vc-hashes-windows.json", "windows", commit)
    record["status"] = "passed"
    record.pop("step")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--shared", type=Path)
    mode.add_argument("--build", action="store_true", help="Pack and check on this Windows runner")
    args = parser.parse_args()
    require(os.name == "nt", "Requires Windows, .NET Framework 4.8+, SDK 8.0.100 and SDK 10.0.405")
    OUT.mkdir(exist_ok=True)
    record = dict(package=ID, mode="shared-input" if args.shared else "windows-independent-build", publication=False,
                  status="failed", step="pack and inspect")
    start = monotonic()
    try:
        with TemporaryDirectory() as folder:
            exercise(Path(folder), record, args.shared)
    finally:
        record["elapsed_seconds"] = round(monotonic() - start, 3)
        (OUT / "legacy-verification.json").write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
