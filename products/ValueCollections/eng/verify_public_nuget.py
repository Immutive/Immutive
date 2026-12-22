"""Verify NuGet.org identity, repository-signed contents and a public-feed consumer."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import subprocess
import sys
import time
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import Request, urlopen
import zipfile

from publish_nuget import read_stable, validate_stable_tag
from release import PACKAGE_ID, require, sha256
from validate import check_consumer

INDEX = "https://api.nuget.org/v3/index.json"
OWNER = "Immutive"
SIGNATURE = ".signature.p7s"


def fetch(url: str) -> bytes:
    with urlopen(Request(url, headers={"User-Agent": "Immutive.ValueCollections release verification"}), timeout=30) as response:
        return response.read()


def resources(index):
    def endpoint(kind):
        matches = [r["@id"] for r in index["resources"] if r["@type"] == kind]
        require(bool(matches) and all(url.startswith("https://") for url in matches), f"Missing HTTPS {kind} resource.")
        return matches[0]
    return endpoint("PackageBaseAddress/3.0.0").rstrip("/"), endpoint("SearchQueryService")


def listing(search, load=fetch):
    url = search + "?" + urlencode({"q": PACKAGE_ID, "prerelease": "false", "take": "100", "semVerLevel": "2.0.0"})
    matches = [r for r in json.loads(load(url))["data"] if r["id"].casefold() == PACKAGE_ID.casefold()]
    require(len(matches) <= 1, "Ambiguous exact package ID in public search.")
    return matches[0] if matches else None


def verify_owner(entry):
    owners = entry.get("owners")
    if isinstance(owners, str):
        owners = [owners]
    require(isinstance(owners, list) and all(isinstance(owner, str) for owner in owners)
            and {owner.casefold() for owner in owners} == {OWNER.casefold()},
            "Public package owner is not exclusively Immutive.")
    print(f"Verified public owner: {OWNER}", flush=True)


def check_available(base, search, version, load=fetch):
    try:
        versions = json.loads(load(f"{base}/{PACKAGE_ID.lower()}/index.json"))["versions"]
    except HTTPError as error:
        if error.code != 404:
            raise
        print("Package ID not present in NuGet.org flat container.", flush=True)
        return
    require(version not in versions, "This package version already exists; do not republish.")
    entry = listing(search, load)
    require(entry is not None, "Existing ID is not listed; ownership cannot be verified.")
    verify_owner(entry)


def contents(path: Path, published=False):
    with zipfile.ZipFile(path) as archive:
        names = archive.namelist()
        require(len(set(names)) == len(names), "Duplicate ZIP entry.")
        require(archive.testzip() is None, "Package ZIP integrity failure.")
        if published:
            require(SIGNATURE in names, "NuGet.org repository signature entry missing.")
        # NuGet.org adds a repository signature. Every other entry must match.
        return {name: archive.read(name) for name in names if name != SIGNATURE}


def compare_packages(release_path: Path, feed_path: Path):
    require(contents(release_path) == contents(feed_path, published=True),
            "Public feed package differs from the verified GitHub Release (excluding signature).")


def wait_published(base, search, version, destination, load=fetch, sleep=time.sleep):
    name = PACKAGE_ID.lower()
    url = f"{base}/{name}/{version}/{name}.{version}.nupkg"
    for attempt in range(1, 31):
        try:
            entry = listing(search, load)
            if entry and version in [v["version"] for v in entry["versions"]]:
                verify_owner(entry)
                destination.write_bytes(load(url))
                return
        except HTTPError as error:
            if error.code != 404 and error.code != 429 and not 500 <= error.code < 600:
                raise
        except URLError:
            pass
        print(f"Waiting for NuGet.org indexing ({attempt}/30). Do not repeat publication.", flush=True)
        if attempt < 30:
            sleep(30)
    raise ValueError("Public package was not indexed in the verification window. Check public state; do not repeat push.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--directory", type=Path, required=True)
    parser.add_argument("--availability-only", action="store_true")
    args = parser.parse_args()
    try:
        validate_stable_tag(args.tag)
        manifest, _ = read_stable(args.directory)
        require(manifest["tag"] == args.tag and manifest["tag_verified"] is True and manifest["prerelease"] is False,
                "Expected verified stable GitHub Release.")
        version = args.tag[1:]
        base, search = resources(json.loads(fetch(INDEX)))
        if args.availability_only:
            check_available(base, search, version)
            return 0
        feed = args.directory.parent / "public-nuget" / manifest["package_file"]
        require(not feed.parent.exists(), "Public verification requires a fresh directory.")
        feed.parent.mkdir()
        wait_published(base, search, version, feed)
        compare_packages(args.directory / manifest["package_file"], feed)
        subprocess.run(["dotnet", "nuget", "verify", str(feed), "--all"], check=True)
        subprocess.run(["dotnet", "run", "--file", "eng/check_debug_symbols.cs", "--", str(feed), manifest["commit"]], check=True)
        check_consumer(version, INDEX, expected_package=feed)
        print(f"GitHub Release SHA-256: {manifest['package_sha256']}; NuGet.org SHA-256: {sha256(feed)}")
        print(f"Verified public version {version}, unmodified package contents, Source Link, and isolated consumer.", flush=True)
        return 0
    except (ValueError, OSError, KeyError, TypeError, zipfile.BadZipFile, subprocess.CalledProcessError) as error:
        print(f"Public NuGet verification failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
