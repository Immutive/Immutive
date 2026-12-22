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
from quality import publication

REPO = "Immutive/StructuralView"
COPY = re.compile(r"website/(?:content/[\w.-]+\.md|reference/(?:translations|supplement|guidance)\.tsv)")


def output(*args, cwd=ROOT):
    return subprocess.check_output(args, cwd=cwd, text=True).strip()


def stable_releases():
    lines = output("gh", "api", "--paginate", f"repos/{REPO}/releases?per_page=100", "--jq", ".[] | @json")
    versions = set()
    for line in lines.split("\n"):
        if not line:
            continue
        item = json.loads(line)
        tag = item["tag_name"]
        # Only StructuralView owns a selector entry. An Invariants release can serve many sites.
        version = tag.removeprefix("structuralview/v") if tag.startswith("structuralview/v") else tag.removeprefix("v")
        if (item["prerelease"] or item["draft"] or tag == version or not VERSION.fullmatch(version)):
            continue
        if version in versions:
            raise ValueError(f"Multiple published StructuralView tags for {version}")
        versions.add(version)
        yield version, item


def verified_main(sha):
    runs = json.loads(output("gh", "api", f"repos/{REPO}/actions/workflows/verify.yml/runs"
                             f"?branch=main&event=push&head_sha={sha}&per_page=1"))
    run = runs["workflow_runs"][0]
    if (run["head_sha"] != sha or run["head_repository"]["full_name"] != REPO
            or run["path"] != ".github/workflows/verify.yml" or run["status"] != "completed"
            or run["conclusion"] != "success"):
        raise ValueError(f"No successful Verify push for {sha}")
    return run["id"]


def product_packages(version, release, commit, quality_out):
    """Verify both public releases before any documentation build. Never select latest."""
    manifest = json.loads(output("git", "show", f"{commit}:eng/products.json"))
    if manifest["schema"] != 1:
        raise ValueError("Unsupported product manifest")
    minimum = manifest["products"]["structuralview"]["invariantsMinimum"]
    if not VERSION.fullmatch(minimum):
        raise ValueError("Expected a stable Invariants minimum")
    tag = f"invariants/v{minimum}"
    dep_sha = output("git", "rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}")
    output("git", "merge-base", "--is-ancestor", dep_sha, "HEAD")
    verified_main(dep_sha)
    dependency = json.loads(output("gh", "api", f"repos/{REPO}/releases/tags/invariants%2Fv{minimum}"))
    for product, number, item, sha in (("invariants", minimum, dependency, dep_sha),
                                        ("structuralview", version, release, commit)):
        notes = re.findall(r"^\*\*SHA-256\*\*\s+`([0-9a-f]{64})`\s*$", item["body"] or "", re.M)
        if (len(notes) != 1 or item["tag_name"] != f"{product}/v{number}"
                or item["target_commitish"] != sha or item["draft"] or item["prerelease"]):
            raise ValueError(f"Invalid public release for {product} {number}")
        nuget.check_nuget(ROOT, number, notes[0], True, product=product, signatures_only=True,
                          quality_out=quality_out if product == "invariants" else None)
    if not (quality_out / "site/quality.json").is_file():
        raise ValueError("Missing verified Invariants evidence")
    return {"version": minimum, "sha": dep_sha}


def release_packages(version, release, sha, quality_out=None):
    # Accept only known, dependency-closed sets from the official, signed release.
    # Presence in the development tree alone never authorizes a package.
    assets = {asset["name"] for asset in release["assets"]}
    names = [name for name in DEPENDENCIES if f"{name}.{version}.nupkg" in assets]
    if CORE not in names or any(dep not in names for name in names
                                for dep in DEPENDENCIES[name] if dep in DEPENDENCIES):
        raise ValueError(f"Missing package dependency in {version}")
    digest = re.search(r"^\*\*SHA-256\*\*\s+`([0-9a-f]{64})`\s*$", release["body"] or "", re.M)
    if not digest:
        raise ValueError(f"No release digest for {version}")
    proof = None
    if output("git", "ls-tree", "--name-only", sha, "--", publication.MARKER):
        if names != list(DEPENDENCIES):
            raise ValueError("Expected the complete Invariants release set")
        release, proof = publication.separate(release, version, nuget.download)
    downloads = nuget.check_metadata(release, version, sha, digest.group(1), names)
    for name, (url, checksum) in downloads.items():
        data = nuget.download(url)
        expected = nuget.check_package(data, version, sha, checksum, name)
        if name == publication.PACKAGE and proof is not None:
            publication.from_tag(ROOT, quality_out, data, version, sha, proof)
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


def build(archive, version, sha, revision, source, packages=None, quality=None, invariants=None):
    # Run the build and browser in an isolated scratch directory without GitHub credentials.
    env = {k: v for k, v in os.environ.items() if k not in {"GH_TOKEN", "GITHUB_TOKEN", "GITHUB_OUTPUT"}}
    with TemporaryDirectory() as tmp:
        site = Path(tmp) / "site"

        def run(script, *args):
            subprocess.run([sys.executable, "website/" + script, *args], check=True, cwd=source, env=env)

        if version == "next":
            subprocess.run([sys.executable, "eng/dev.py", "check", "invariants-quality"],
                           cwd=source, env=env, check=True)
            quality = source / "artifacts/quality/invariants/site"
        run("build.py", "--version", version, "--sha", sha, "--output", site,
            *(["--invariants-quality", quality] if quality else []),
            *(["--invariants-release", invariants["version"], invariants["sha"]] if invariants else []),
            *(["--packages", *packages] if packages else []))
        run("check.py", "--site", site)
        run("browser_test.py", "--site", site)
        info = read_json(site / "site.json")
        if info.get("invariants") != invariants:
            raise ValueError("Built site does not match the selected Invariants release")
        if packages and sorted(info["packages"]) != sorted(packages):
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
        tag = release.get("tag_name", f"v{version}")
        commit = output("git", "rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}")
        output("git", "merge-base", "--is-ancestor", commit, sha)
        verified_main(commit)
        with TemporaryDirectory() as tmp:
            evidence = Path(tmp) / "quality"
            invariants = None
            if tag == f"structuralview/v{version}":
                invariants = product_packages(version, release, commit, evidence)
                packages = list(DEPENDENCIES)
            else:
                packages = release_packages(version, release, commit, evidence)
            patch = ROOT / "website" / "errata" / (version + ".patch") if version == correction else None
            with source_tree(commit, patch) as source:
                build(archive, version, commit, sha if patch else commit, source, packages,
                      evidence / "site" if evidence.is_dir() else None, invariants)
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
