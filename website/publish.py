"""Read-only CI preparation. Never pass the archive push or Pages token to a build."""

import argparse
from contextlib import contextmanager
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

from releases import CORE, VERSION, assemble, catalog, prefix, put, read_json, recover

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "eng"))
import verify_nuget as nuget
from package_set import DEPENDENCIES

REPO = "Immutive/StructuralView"
COPY = re.compile(r"website/(?:content/[\w.-]+\.md|reference/(?:translations|supplement|guidance)\.tsv)")


def output(*args, cwd=ROOT):
    return subprocess.check_output(args, cwd=cwd, text=True).strip()


def stable_releases():
    lines = output("gh", "api", "--paginate", f"repos/{REPO}/releases?per_page=100", "--jq", ".[] | @json")
    for line in lines.split("\n"):
        if not line:
            continue
        item = json.loads(line)
        tag = item["tag_name"]
        if (not item["prerelease"] and not item["draft"]
                and tag.startswith("v") and VERSION.fullmatch(tag[1:])):
            yield tag[1:], item


def verified_main(sha):
    runs = json.loads(output("gh", "api", f"repos/{REPO}/actions/workflows/verify.yml/runs"
                             f"?branch=main&event=push&head_sha={sha}&per_page=1"))
    run = runs["workflow_runs"][0]
    if (run["head_sha"] != sha or run["head_repository"]["full_name"] != REPO
            or run["path"] != ".github/workflows/verify.yml" or run["status"] != "completed"
            or run["conclusion"] != "success"):
        raise ValueError(f"No successful Verify push for {sha}")
    return run["id"]


def release_packages(version, release, sha):
    # Accept only known, dependency-closed sets from the official, signed release.
    # Presence in the development tree alone never authorizes a package.
    assets = {asset["name"] for asset in release["assets"]}
    names = [name for name in DEPENDENCIES if f"{name}.{version}.nupkg" in assets]
    if CORE not in names or any(dep not in names for name in names
                                for dep in DEPENDENCIES[name] if dep.startswith(CORE)):
        raise ValueError(f"Missing package dependency in {version}")
    digest = re.search(r"^\*\*SHA-256\*\*\s+`([0-9a-f]{64})`\s*$", release["body"] or "", re.M)
    if not digest:
        raise ValueError(f"No release digest for {version}")
    downloads = nuget.check_metadata(release, version, sha, digest.group(1), names)
    for name, (url, checksum) in downloads.items():
        expected = nuget.check_package(nuget.download(url), version, sha, checksum, name)
        if not nuget.check_published(ROOT, version, expected, name, preflight=True):
            raise ValueError(f"{name} {version} is not yet indexed on NuGet.org. Retry after publication.")
    return names


@contextmanager
def source_tree(sha, patch):
    with TemporaryDirectory() as tmp:
        source = Path(tmp) / "tag"
        output("git", "worktree", "add", "--detach", str(source), sha)
        try:
            if patch:
                output("git", "apply", "--index", str(patch), cwd=source)
                files = output("git", "diff", "--cached", "--no-renames", "--name-only", cwd=source).splitlines()
                if not files or any(not COPY.fullmatch(path) or (source / path).is_symlink() for path in files):
                    raise ValueError("Only guide Markdown and reference text tables can be corrected")
            yield source
        finally:
            output("git", "worktree", "remove", "--force", str(source))


def build(archive, version, sha, revision, source, packages=None):
    # Run the build and browser in an isolated scratch directory without GitHub credentials.
    env = {k: v for k, v in os.environ.items() if k not in {"GH_TOKEN", "GITHUB_TOKEN", "GITHUB_OUTPUT"}}
    with TemporaryDirectory() as tmp:
        site = Path(tmp) / "site"

        def run(script, *args):
            subprocess.run([sys.executable, "website/" + script, *args], check=True, cwd=source, env=env)

        run("build.py", "--version", version, "--sha", sha, "--output", site,
            *(["--packages", *packages] if packages else []))
        run("check.py", "--site", site)
        run("browser_test.py", "--site", site)
        if packages and sorted(read_json(site / "site.json")["packages"]) != sorted(packages):
            raise ValueError("Built site does not match the published package set")
        put(archive, site, version, sha, revision=revision, replace=revision != sha)


def reconcile(archive, sha, correction):
    existing = catalog(archive)
    if correction and (correction not in existing or not VERSION.fullmatch(correction)):
        raise ValueError("Choose a previously archived stable version")
    if existing.get("next", {}).get("sha") != sha:
        build(archive, "next", sha, sha, ROOT)
    # GitHub Actions can coalesce pending runs. Reconcile the entire list, never
    # just the release that happened to trigger the surviving run.
    updated = set()
    for version, release in stable_releases():
        if version in existing and version != correction:
            continue
        commit = output("git", "rev-parse", "--verify", f"refs/tags/v{version}^{{commit}}")
        output("git", "merge-base", "--is-ancestor", commit, sha)
        verified_main(commit)
        packages = release_packages(version, release, commit)
        patch = ROOT / "website" / "errata" / (version + ".patch") if version == correction else None
        with source_tree(commit, patch) as source:
            build(archive, version, commit, sha if patch else commit, source, packages)
        updated.add(version)
    if correction and correction not in updated:
        raise ValueError("No matching public release")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--operation", choices=("refresh", "correct", "recover"), default="refresh")
    parser.add_argument("--version")
    parser.add_argument("--snapshot", type=Path)
    args = parser.parse_args()
    sha = output("git", "rev-parse", "HEAD")
    run_id = verified_main(sha)
    if args.operation == "recover":
        prefix(args.version)
        recover(args.archive, args.snapshot, args.version)
    elif args.operation == "correct" and not args.version:
        raise ValueError("Supply the release version to correct")
    else:
        reconcile(args.archive, sha, args.version if args.operation == "correct" else None)
    assemble(args.archive, args.output)
    if os.getenv("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
            print(f"verify_id={run_id}", file=f)


if __name__ == "__main__":
    main()
