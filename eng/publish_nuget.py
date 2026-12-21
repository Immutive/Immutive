"""Verify stable GitHub Release assets before promoting to nuget.org (read-only)."""
from __future__ import annotations

import argparse
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

from release import GitHub, PACKAGE_ID, REPOSITORY, compare_assets, read_candidate, require


def validate_stable_tag(tag: str) -> None:
    require(re.fullmatch(r"v(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)", tag) is not None,
            "Only canonical stable version tags are allowed.")


def read_stable(directory: Path):
    manifest, paths = read_candidate(directory)
    require(manifest["version"] in {"1.0.0", "1.0.1", "1.0.2"} or "quality_sha256" in manifest,
            "New stable releases must include a quality archive.")
    return manifest, paths


def verify(client: GitHub, tag: str, directory: Path) -> Path:
    validate_stable_tag(tag)
    manifest, paths = read_stable(directory)
    require(manifest["tag"] == tag and manifest["tag_verified"] is True
            and manifest["prerelease"] is False, "Not the verified stable release.")
    info = client.find_release(tag)
    require(info is not None and info["tag_name"] == tag
            and info["draft"] is False and info["prerelease"] is False,
            "A published stable GitHub Release is required.")
    require(client.resolve_tag(tag) == manifest["commit"], "Release tag differs from manifest.")
    require(not compare_assets(client, client.assets(info["id"]), paths), "Release assets are incomplete.")
    package = directory / manifest["package_file"]
    with zipfile.ZipFile(package) as archive:
        specs = [name for name in archive.namelist() if name.endswith(".nuspec")]
        require(len(specs) == 1, "Expected exactly one nuspec.")
        spec = ET.fromstring(archive.read(specs[0]))
        for element in spec.iter():
            element.tag = element.tag.rsplit("}", 1)[-1]
        require(spec.findtext("./metadata/id") == PACKAGE_ID
                and spec.findtext("./metadata/version") == manifest["version"],
                "Package identity differs from manifest.")
        repository = spec.find("./metadata/repository")
        require(repository is not None and repository.get("url") == f"https://github.com/{REPOSITORY}"
                and repository.get("commit") == manifest["commit"],
                "Package source differs from manifest.")
    require(client.resolve_tag(tag) == manifest["commit"], "Release tag changed during verification.")
    return package


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--directory", type=Path, required=True)
    parser.add_argument("--download", action="store_true")
    args = parser.parse_args()
    try:
        validate_stable_tag(args.tag)
        client = GitHub()
        if args.download:
            require(not args.directory.exists(), "Download must use a fresh directory.")
            client.command(["release", "download", args.tag, "--repo", REPOSITORY, "--dir", str(args.directory)])
        package = verify(client, args.tag, args.directory)
        print(f"Verified stable release: {package}")
        return 0
    except (ValueError, OSError, KeyError, TypeError, zipfile.BadZipFile, ET.ParseError) as error:
        print(f"NuGet release verification failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
