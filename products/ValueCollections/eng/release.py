"""Prepare verified NuGet assets and publish by version tag or reviewed main request."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

from quality import archive
from validate import PACKAGE_ID, ROOT, SEMVER, check_repository, inspect_package, require


REPOSITORY = "Immutive/ValueCollections"
MANIFEST_NAME = "release-manifest.json"
CHECKSUM_NAME = "SHA256SUMS"
REQUEST_PATH = Path(".github/release-request.json")
PRODUCTS = Path(__file__).with_name("products.json")
FULL_STEPS = {
    "repository", "harness", "restore", "build", "test", "coverage", "pack",
    "package assets", "Source Link", "package consumer",
}


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def git(*args: str) -> str:
    return subprocess.run(
        ["git", *args], cwd=ROOT, text=True, check=True,
        stdout=subprocess.PIPE, stderr=subprocess.PIPE,
    ).stdout.strip()


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, "Duplicate release configuration field.")
        result[key] = value
    return result


def product_tag(version: str) -> str:
    """Use one version source. Changing the publication scope requires an explicit code review."""
    require(PRODUCTS.is_file() and not PRODUCTS.is_symlink(), "Expected a regular eng/products.json.")
    data = json.loads(PRODUCTS.read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    require(isinstance(data, dict) and type(data.get("schema")) is int and data == {
        "schema": 1, "products": {"valuecollections": {"tagPrefix": "v", "packages": [PACKAGE_ID]}}
    }, "Expected the single ValueCollections product and its version tag prefix.")
    return data["products"]["valuecollections"]["tagPrefix"] + version


def validate_tag(tag: str, version: str) -> None:
    require(SEMVER.fullmatch(version) is not None, "Release version must be canonical SemVer.")
    require(all(not part.isdigit() or part == "0" or not part.startswith("0")
                for part in version.partition("-")[2].split(".")),
            "Numeric prerelease identifiers must not have leading zeroes.")
    require(tag == product_tag(version), "Release tag must equal v plus Directory.Build.props Version.")


def validate_commit(commit: str) -> None:
    require(re.fullmatch(r"[0-9a-f]{40}|[0-9a-f]{64}", commit) is not None,
            "Release commit must be a full SHA-1 or SHA-256 Git object ID.")


def validate_evidence(modern: dict, legacy: dict, version: str, commit: str, package_hash: str) -> None:
    for name, report in (("Modern", modern), ("Framework", legacy)):
        require(report.get("status") == "passed", f"{name} verification did not pass.")
        require(report.get("version") == version, f"{name} verification used another version.")
        require(report.get("commit") == commit, f"{name} verification used another commit.")
        require(report.get("package_sha256") == package_hash,
                f"{name} verification must use the exact package being released.")
    require(modern.get("mode") == "full" and FULL_STEPS <= set(modern.get("steps", [])),
            "A complete modern verification report is required.")
    require(modern.get("working_tree_dirty") is False, "Modern verification must use a clean checkout.")
    require(modern.get("source_link") == commit, "Source Link verification must match the release commit.")
    counters = modern.get("tests", {})
    require(int(counters.get("executed", 0)) > 0 and not any(
        int(counters.get(name, 0)) for name in ("failed", "error", "timeout", "aborted", "notRunnable")
    ), "Modern verification must execute passing tests.")


def checksums(paths: list[Path]) -> str:
    return "".join(f"{sha256(path)}  {path.name}\n" for path in sorted(paths, key=lambda path: path.name))


def stage_candidate(package: Path, destination: Path, *, version: str, commit: str,
                    tag: str, tag_verified: bool, modern: dict, legacy: dict) -> dict:
    validate_tag(tag, version)
    validate_commit(commit)
    require(package.name == f"{PACKAGE_ID}.{version}.nupkg", "Unexpected package filename.")
    require(package.is_file() and not package.is_symlink(), "Package must be a regular file.")
    digest = sha256(package)
    validate_evidence(modern, legacy, version, commit, digest)
    manifest = {
        "schema": 1, "repository": REPOSITORY, "package_id": PACKAGE_ID, "version": version,
        "tag": tag, "commit": commit, "prerelease": "-" in version, "tag_verified": tag_verified,
        "license": "Apache-2.0", "package_file": package.name,
        "package_sha256": digest, "package_size": package.stat().st_size,
    }
    expected_names = {package.name, MANIFEST_NAME, CHECKSUM_NAME}
    destination.mkdir(parents=True, exist_ok=True)
    require(all(path.name in expected_names and path.is_file() and not path.is_symlink()
                for path in destination.iterdir()),
            "Release staging directory contains unexpected files.")
    staged_package = destination / package.name
    require(package.resolve() != staged_package.resolve(), "Stage from the verified package outside the output directory.")
    shutil.copyfile(package, staged_package)
    write_metadata(destination, manifest)
    return manifest


def write_metadata(directory: Path, manifest: dict) -> None:
    path = directory / MANIFEST_NAME
    path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    covered = [directory / manifest["package_file"], path]
    if "quality_sha256" in manifest:
        covered.append(directory / archive.NAME)
    (directory / CHECKSUM_NAME).write_text(checksums(covered), encoding="utf-8")


def attach_quality(directory: Path, site: Path, samples: list) -> None:
    manifest, _ = read_candidate(directory)
    data = archive.encode(site, samples)
    archive.verify(data, directory / manifest["package_file"], manifest, reproduce=True)
    path = directory / archive.NAME
    with path.open("xb") as stream:
        stream.write(data)
    manifest["quality_sha256"] = sha256(path)
    write_metadata(directory, manifest)
    read_candidate(directory, require_quality=True)


def read_candidate(directory: Path, *, require_quality: bool = False) -> tuple[dict, list[Path]]:
    manifest = json.loads((directory / MANIFEST_NAME).read_text(encoding="utf-8"))
    require(manifest.get("schema") == 1 and manifest.get("repository") == REPOSITORY
            and manifest.get("package_id") == PACKAGE_ID and manifest.get("license") == "Apache-2.0",
            "Unexpected release manifest identity or schema.")
    version, tag, commit = manifest["version"], manifest["tag"], manifest["commit"]
    validate_tag(tag, version)
    validate_commit(commit)
    require(manifest.get("prerelease") is ("-" in version), "Release prerelease flag disagrees with its version.")
    filename = f"{PACKAGE_ID}.{version}.nupkg"
    require(manifest.get("package_file") == filename, "Release manifest has an unexpected package path.")
    names = {filename, MANIFEST_NAME, CHECKSUM_NAME}
    require(not require_quality or "quality_sha256" in manifest, "Publishing requires a quality archive.")
    if "quality_sha256" in manifest:
        names.add(archive.NAME)
    require({path.name for path in directory.iterdir()} == names,
            "Release candidate must contain only the declared assets.")
    paths = [directory / name for name in sorted(names)]
    require(all(path.is_file() and not path.is_symlink() for path in paths), "Release assets must be regular files.")
    package = directory / filename
    require(sha256(package) == manifest["package_sha256"] and package.stat().st_size == manifest["package_size"],
            "Release package differs from its verified digest or size.")
    if "quality_sha256" in manifest:
        report = directory / archive.NAME
        require(sha256(report) == manifest["quality_sha256"], "Quality archive digest mismatch.")
        archive.verify(report.read_bytes(), package, manifest, reproduce=require_quality)
    expected = checksums([path for path in paths if path.name != CHECKSUM_NAME])
    require((directory / CHECKSUM_NAME).read_text(encoding="utf-8") == expected,
            "Release checksums do not match the candidate files.")
    return manifest, paths


def prepare(artifacts: Path, tag: str | None, require_tag: bool) -> None:
    version = check_repository()
    tag = tag or product_tag(version)
    validate_tag(tag, version)
    commit = git("rev-parse", "--verify", "HEAD")
    require(not git("status", "--porcelain"), "Prepare a release from a clean checkout.")
    if require_tag:
        require(git("rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}") == commit,
                "The local release tag must identify the verified checkout.")
    package = artifacts / f"{PACKAGE_ID}.{version}.nupkg"
    require(inspect_package(package, version) == commit, "Packed repository commit differs from the checkout.")
    modern = json.loads((artifacts / "verification.json").read_text(encoding="utf-8"))
    legacy = json.loads((artifacts / "legacy" / "legacy-verification.json").read_text(encoding="utf-8"))
    destination = artifacts / "release"
    stage_candidate(package, destination, version=version, commit=commit, tag=tag,
                    tag_verified=require_tag, modern=modern, legacy=legacy)
    read_candidate(destination)
    print(f"Prepared {tag} from verified package bytes: {destination}")
    if not require_tag:
        print("Candidate only: no tag was required and no Release was published.")


class GitHub:
    """Use the runner's gh CLI; credentials stay in GH_TOKEN."""

    def command(self, args: list[str], data: bytes | None = None) -> bytes:
        result = subprocess.run(["gh", *args], input=data, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        if result.returncode:
            raise ValueError(result.stderr.decode("utf-8", errors="replace").strip())
        return result.stdout

    def api(self, method: str, suffix: str, data: dict | None = None):
        args = ["api", f"repos/{REPOSITORY}/{suffix}", "--method", method,
                "-H", "Accept: application/vnd.github+json", "-H", "X-GitHub-Api-Version: 2026-03-10"]
        payload = None
        if data is not None:
            args += ["--input", "-"]
            payload = json.dumps(data).encode("utf-8")
        return json.loads(self.command(args, payload))

    def pages(self, suffix: str):
        page = 1
        while True:
            batch = self.api("GET", f"{suffix}?per_page=100&page={page}")
            require(isinstance(batch, list), "Expected a paginated GitHub list.")
            yield from batch
            if len(batch) < 100:
                return
            page += 1

    def resolve_tag(self, tag: str) -> str:
        value = self.api("GET", f"git/ref/tags/{tag}")["object"]
        visited = set()
        while value["type"] == "tag":
            require(value["sha"] not in visited, "Cyclic annotated tag.")
            visited.add(value["sha"])
            value = self.api("GET", f"git/tags/{value['sha']}")["object"]
        require(value["type"] == "commit", "Release tag must point to a commit.")
        return value["sha"]

    def ensure_tag(self, tag: str, commit: str) -> None:
        references = self.api("GET", f"git/matching-refs/tags/{tag}")
        require(isinstance(references, list), "Expected a Git tag reference list.")
        matches = [value for value in references if value.get("ref") == f"refs/tags/{tag}"]
        require(len(matches) <= 1, "Duplicate Git tag references.")
        if not matches:
            # A concurrent creation fails rather than replacing its reference.
            self.api("POST", "git/refs", {"ref": f"refs/tags/{tag}", "sha": commit})
        require(self.resolve_tag(tag) == commit,
                "Existing release tag identifies another commit; it will not be moved.")

    def find_release(self, tag: str) -> dict | None:
        # Listing with the write token includes drafts, so interrupted uploads can resume.
        return next((release for release in self.pages("releases") if release["tag_name"] == tag), None)

    def assets(self, release_id: int) -> list[dict]:
        return list(self.pages(f"releases/{release_id}/assets"))

    def digest(self, asset: dict) -> str:
        digest = asset.get("digest", "")
        if isinstance(digest, str) and re.fullmatch(r"sha256:[0-9a-f]{64}", digest):
            return digest.removeprefix("sha256:")
        data = self.command(["api", f"repos/{REPOSITORY}/releases/assets/{asset['id']}",
                             "-H", "Accept: application/octet-stream"])
        return hashlib.sha256(data).hexdigest()

    def upload(self, tag: str, paths: list[Path]) -> None:
        # No --clobber: a competing or unexpected asset must cause a failure.
        self.command(["release", "upload", tag, *(str(path) for path in paths), "--repo", REPOSITORY])


def marker(commit: str) -> str:
    return f"<!-- immutive-valuecollections-release:{commit} -->"


def compare_assets(client: GitHub, current: list[dict], expected: list[Path]) -> list[Path]:
    by_name = {asset["name"]: asset for asset in current}
    require(len(by_name) == len(current), "Duplicate Release asset names.")
    require(set(by_name) <= {path.name for path in expected}, "Release contains unexpected assets; no changes made.")
    missing = []
    for path in expected:
        asset = by_name.get(path.name)
        if asset is None:
            missing.append(path)
        else:
            require(asset.get("state") == "uploaded" and asset.get("size") == path.stat().st_size
                    and client.digest(asset) == sha256(path),
                    f"Existing asset differs: {path.name}. It will not be overwritten.")
    return missing


def publish_candidate(client: GitHub, manifest: dict, paths: list[Path]) -> str:
    require(manifest.get("tag_verified") is True, "A dry-run candidate cannot be published.")
    tag, commit = manifest["tag"], manifest["commit"]
    require(client.resolve_tag(tag) == commit, "Remote tag no longer matches the verified commit.")
    release = client.find_release(tag)
    if release is None:
        release = client.api("POST", "releases", {
            "tag_name": tag, "target_commitish": commit, "name": tag, "draft": True,
            "prerelease": manifest["prerelease"], "make_latest": "false",
            "body": f"{marker(commit)}\n\n"
                    f"NuGet package: {PACKAGE_ID} {manifest['version']}\n\n"
                    f"Source commit: {commit}\n\n"
                    "Download the .nupkg asset and add it to a local NuGet source. "
                    "SHA256SUMS covers the package, manifest and quality.zip. Open index.html after extraction.\n\n"
                    "License: Apache-2.0. LICENSE and NOTICE are included in the package.",
            "generate_release_notes": True,
        })
    require(release["tag_name"] == tag and release["prerelease"] is manifest["prerelease"],
            "Existing Release identity or prerelease classification differs.")
    missing = compare_assets(client, client.assets(release["id"]), paths)
    if not release["draft"]:
        require(not missing, "Published Release is incomplete; it will not be changed.")
        return release["html_url"]
    require(marker(commit) in (release.get("body") or ""),
            "Existing draft is not this verified release; it will not be published.")
    if missing:
        client.upload(tag, missing)
    require(not compare_assets(client, client.assets(release["id"]), paths), "Not all assets were uploaded.")
    require(client.resolve_tag(tag) == commit, "Remote tag changed during upload; draft left unpublished.")
    published = client.api("PATCH", f"releases/{release['id']}", {
        "draft": False, "prerelease": manifest["prerelease"],
        "make_latest": "false" if manifest["prerelease"] else "legacy",
    })
    require(published.get("draft") is False, "GitHub did not publish the verified Release.")
    return published["html_url"]


def require_publish_context(manifest: dict, environment: dict) -> None:
    require(environment.get("GITHUB_ACTIONS") == "true"
            and environment.get("GITHUB_REPOSITORY") == REPOSITORY
            and environment.get("GITHUB_EVENT_NAME") == "push"
            and environment.get("GITHUB_REF") == f"refs/tags/{manifest['tag']}",
            "Publishing is allowed only in this repository's matching tag-push workflow.")


def require_request_context(commit: str, environment: dict) -> None:
    validate_commit(commit)
    require(environment.get("GITHUB_ACTIONS") == "true"
            and environment.get("GITHUB_REPOSITORY") == REPOSITORY
            and environment.get("GITHUB_EVENT_NAME") == "push"
            and environment.get("GITHUB_REF") == "refs/heads/main"
            and environment.get("GITHUB_SHA") == commit,
            "Release requests are allowed only for this repository's matching main-push checkout.")


def validate_request(path: Path, version: str) -> None:
    require(path.is_file() and not path.is_symlink(), "A committed regular release-request.json is required.")
    request = json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    require(isinstance(request, dict) and set(request) == {"schema", "version"}
            and type(request["schema"]) is int and request["schema"] == 1
            and isinstance(request["version"], str),
            "Release request must contain exactly schema 1 and a version string.")
    validate_tag(f"v{request['version']}", version)


def publish_request(client: GitHub, artifacts: Path, environment: dict) -> str:
    commit = git("rev-parse", "--verify", "HEAD")
    require_request_context(commit, environment)
    require(not git("status", "--porcelain"), "Release requests require a clean checkout.")
    require(git("ls-files", "--error-unmatch", "--", REQUEST_PATH.as_posix()) == REQUEST_PATH.as_posix(),
            "Release request must belong to the checked-out commit.")
    version = check_repository()
    validate_request(ROOT / REQUEST_PATH, version)
    manifest, _ = read_candidate(artifacts / "release")
    require(manifest["version"] == version and manifest["commit"] == commit,
            "Release candidate belongs to another requested version or commit.")
    package = artifacts / manifest["package_file"]
    require(inspect_package(package, version) == commit,
            "Packed repository commit differs from the request checkout.")
    require(sha256(package) == manifest["package_sha256"],
            "Release candidate differs from the verified package.")
    modern = json.loads((artifacts / "verification.json").read_text(encoding="utf-8"))
    legacy = json.loads((artifacts / "legacy" / "legacy-verification.json").read_text(encoding="utf-8"))
    validate_evidence(modern, legacy, version, commit, manifest["package_sha256"])
    tag = manifest["tag"]
    local_tag = git("tag", "--list", tag)
    if local_tag:
        require(git("rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}") == commit,
                "Existing local release tag identifies another commit; it will not be moved.")
    # All request, checkout, package, manifest and verification checks precede writes.
    client.ensure_tag(tag, commit)
    if not local_tag:
        git("tag", tag, commit)
    require(git("rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}") == commit,
            "The local release tag must identify the verified request checkout.")
    require(client.resolve_tag(tag) == commit, "Remote tag changed before release preparation.")
    # Upgrade only the tag assertion. Never repack or recreate the measured archive.
    write_metadata(artifacts / "release", dict(manifest, tag_verified=True))
    verified, paths = read_candidate(artifacts / "release")
    return publish_candidate(client, verified, paths)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    prepare_parser = commands.add_parser("prepare", help="Stage assets after modern and Windows verification.")
    prepare_parser.add_argument("--artifacts", type=Path, default=ROOT / "artifacts")
    prepare_parser.add_argument("--tag", help="Must equal v plus the committed package version.")
    prepare_parser.add_argument("--require-tag", action="store_true", help="Require that tag at HEAD.")
    publish_parser = commands.add_parser("publish", help="Publish only from a matching GitHub tag-push event.")
    publish_parser.add_argument("--assets", type=Path, default=ROOT / "artifacts" / "release")
    request_parser = commands.add_parser("request", help="Publish a committed release request from a verified main push.")
    request_parser.add_argument("--artifacts", type=Path, default=ROOT / "artifacts")
    args = parser.parse_args()
    try:
        if args.command == "prepare":
            prepare(args.artifacts.resolve(), args.tag, args.require_tag)
        elif args.command == "request":
            read_candidate(args.artifacts.resolve() / "release", require_quality=True)
            print(f"Requested release verified and published: {publish_request(GitHub(), args.artifacts.resolve(), os.environ)}")
        else:
            manifest, paths = read_candidate(args.assets.resolve(), require_quality=True)
            require_publish_context(manifest, os.environ)
            require(git("rev-parse", "--verify", "HEAD") == manifest["commit"],
                    "Release candidate belongs to another checkout.")
            print(f"Release assets verified and published: {publish_candidate(GitHub(), manifest, paths)}")
        return 0
    except (ValueError, OSError, KeyError, TypeError, subprocess.CalledProcessError) as error:
        print(f"Release failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
