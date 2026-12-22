"""Check minimum and independent Invariants versions against one unchanged StructuralView set."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

import floor
import packages
import route

sys.path.insert(0, str(packages.SV / "eng"))
from mixed_versions import APP, DLL, TARGETS, consumer, digest, launch, verify_hashes


def inspect(feed, products, key, version, commit, destination):
    destination.mkdir()
    for package in products[key]["packages"]:
        filename = f"{package}.{version}.nupkg"
        shutil.copyfile(feed / filename, destination / filename)
    return route.candidate(products, key, version, destination, commit)["sha256"]


def rehearse(feed, minimum_file=None, minimum_hash=None):
    entries = list(feed.iterdir())
    route.require(not feed.is_symlink() and len(entries) == len(packages.EXPECTED) and all(
        entry.is_file() and not entry.is_symlink() and entry.suffix == ".nupkg" for entry in entries),
        "Pass the complete local integration feed")
    initial = {entry.name: digest(entry) for entry in entries}
    commit = packages.head()
    products = route.manifest()
    props = ET.parse(packages.SV / "Directory.Build.props")
    sv = props.findtext("PropertyGroup/Version")
    current = props.findtext("PropertyGroup/InvariantsVersion")
    minimum = floor.read_minimum(packages.SV)
    baseline = floor.version(minimum)
    route.require(floor.version(current) >= baseline, "Current version is below the reviewed floor")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        local = root / "feed"
        shutil.copyfile(packages.SV / "global.json", root / "global.json")
        hashes = inspect(feed, products, route.SV, sv, commit, local)
        current_hashes = inspect(feed, products, route.INV, current, commit, root / "current")
        original = root / "current" / f"{packages.INV}.{current}.nupkg"
        source, pin = floor.minimum_package(root, minimum, original, minimum_file, minimum_hash)
        _, actual = floor.prepare(root / "minimum", minimum, original, source, pin)
        low = f"{packages.INV}.{minimum}.nupkg"
        shutil.copyfile(root / "minimum/feed" / low, local / low)
        hashes[low] = actual
        if current == minimum:
            major, minor, patch = baseline
            upper = f"{major}.{minor}.{patch + 1}"
            packs = root / "packs"
            packages.run(packages.SV, "pack", "src/" + packages.INV, "-c", "Release",
                         "--artifacts-path", root / "build", "-o", packs, "-warnaserror",
                         "-p:RepositoryUrl=" + route.REPOSITORY, "-p:InvariantsVersion=" + upper,
                         "-p:Version=" + upper)
            higher = route.candidate(products, route.INV, upper, packs, commit)["sha256"]
        else:
            upper, packs, higher = current, root / "current", current_hashes
        high = f"{packages.INV}.{upper}.nupkg"
        shutil.copyfile(packs / high, local / high)
        hashes.update(higher)
        verify_hashes(local, hashes)
        consumer(root / "floor", local, sv, minimum, hashes, direct=False)
        consumer(root / "upgraded", local, sv, upper, hashes, direct=True)
        with ZipFile(local / high) as archive:
            binary = archive.read("lib/net10.0/" + DLL)
        for target in TARGETS:
            output = root / "floor/bin/Release" / target
            path = output / DLL
            route.require(path.read_bytes() != binary, "Expected a different runtime")
            path.unlink()  # The build output may hardlink to the isolated cache.
            path.write_bytes(binary)
            subprocess.run(launch(output / f"{APP}.dll", target), cwd=output, check=True)
        verify_hashes(local, hashes)
    verify_hashes(feed, initial)
    print("PASS mixed Invariants", json.dumps(dict(commit=commit, structuralview=sv,
          minimum=minimum, upgrade=upper, rehearsal=current == minimum, targets=TARGETS,
          minimumSha256=actual, upgradeSha256=higher[high], publication=False)))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--feed", type=Path, required=True)
    parser.add_argument("--minimum-file", type=Path)
    parser.add_argument("--minimum-sha256")
    args = parser.parse_args()
    rehearse(args.feed.absolute(), args.minimum_file, args.minimum_sha256)
