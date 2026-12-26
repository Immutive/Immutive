"""Build and consume an RC locally. Only the separate promotion job may push it."""
import argparse
from dataclasses import replace
from hashlib import sha256
import os
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from package_set import INVARIANTS, NAME, check_member, release_digest, verify_hashes
from product_pack import pack_members
from products import GROUPS, INV, SV, read
from verify_nuget import released_floor
from verify_usage import check_links

ROOT = Path(__file__).resolve().parents[1]
RC = r"[1-9][0-9]*(?:\.(?:0|[1-9][0-9]*)){2}-rc\.[1-9][0-9]*"


def private_floor(source, path, pinned, directory):
    """Keep a private copy of the pinned RC. A generator can execute during the build."""
    match = re.fullmatch(rf"Immutive\.Invariants\.({RC})\.nupkg", path.name)
    if not match or path.is_symlink() or not path.is_file():
        raise ValueError("Expected an original Immutive.Invariants.X.Y.Z-rc.N.nupkg")
    if not re.fullmatch("[a-f0-9]{64}", pinned or ""):
        raise ValueError("Set INVARIANTS_SHA256 to the independently verified RC digest")
    data = path.read_bytes()
    if sha256(data).hexdigest() != pinned:
        raise ValueError("Invariants RC SHA-256 mismatch")
    version = match[1]
    floor = directory / path.name
    floor.write_bytes(data)
    with ZipFile(floor) as archive:
        files = [p.casefold() for p in archive.namelist()]
        if (len(files) != len(set(files)) or ".signature.p7s" in files or
                [p for p in files if p.endswith(".nuspec")] != [INVARIANTS.lower() + ".nuspec"]):
            raise ValueError("Expected exactly one unsigned Invariants package")
        spec = ET.fromstring(archive.read(INVARIANTS + ".nuspec"))
        for key in ("id", "version", "repository"):
            if len(spec.findall(".//{*}" + key)) != 1:
                raise ValueError("Ambiguous Invariants metadata: " + key)
        repo = spec.find("./{*}metadata/{*}repository")
        commit = repo.get("commit", "") if repo is not None else ""
        if not re.fullmatch("[a-f0-9]{40}(?:[a-f0-9]{24})?", commit) or repo.get("type") != "git":
            raise ValueError("Expected the Invariants source commit")
        check_member(archive, INVARIANTS, version, commit)
    subprocess.run(["git", "merge-base", "--is-ancestor", commit, "HEAD"], cwd=source, check=True)
    return floor, version


def verify_consumers(source, home, feed, selected, floor):
    if selected.name == INV:
        from verify_invariants import verify
        shutil.copy(source / "global.json", home)
        verify(home, feed, selected.version, dict(os.environ, NUGET_PACKAGES=str(home / "cache")),
               standalone_only=True)
        return
    from verify_editing import verify as editing
    from verify_desktop import verify as desktop
    check_links(feed / f"{NAME}.{selected.version}.nupkg", source)
    local = home / "consumer-feed"
    shutil.copytree(feed, local)
    shutil.copy(floor, local)
    editing(local, selected.version, invariants_version=selected.minimum)
    desktop(local, selected.version, invariants_version=selected.minimum)


def build(source, name, version, output, floor_file=None):
    if name not in GROUPS or not re.fullmatch(RC, version):
        raise ValueError("Choose a product and a v1+ X.Y.Z-rc.N version (N >= 1)")
    if name == INV and floor_file is not None:
        raise ValueError("Invariants has no floor dependency")
    if output.exists() or output.is_symlink():
        raise FileExistsError(output)
    selected = replace(read(source, name), version=version)
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=source, text=True).strip()
    with TemporaryDirectory() as tmp:
        home = Path(tmp)
        floor = None
        if name == SV:
            if floor_file is not None:
                floor, minimum = private_floor(source, floor_file, os.getenv("INVARIANTS_SHA256"), home)
                selected = replace(selected, minimum=minimum)
            elif selected.minimum.startswith("0."):
                raise ValueError("Before a stable floor is available, supply a pinned Invariants RC")
            else:
                floor = released_floor(source, selected.minimum, home / "release")
        feed = home / "candidate"
        feed.mkdir()
        hashes = pack_members(source, feed, selected, commit, floor, rehearsal=True)
        verify_consumers(source, home, feed, selected, floor)
        verify_hashes(feed, hashes)
        shutil.copytree(feed, output)
        verify_hashes(output, hashes)
    print(f"RC {name} {version} at {commit}, Invariants floor {selected.minimum}, SHA-256 {release_digest(hashes)}")
    for filename, digest in hashes.items():
        print(f"{digest}  {filename}")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    cli.add_argument("product", choices=GROUPS)
    cli.add_argument("version")
    cli.add_argument("output", type=Path)
    cli.add_argument("--floor-file", type=Path, help="Invariants RC pinned by INVARIANTS_SHA256")
    args = cli.parse_args()
    build(ROOT, args.product, args.version, args.output, args.floor_file)
