"""Prepare one release unit from the tested feed. This program cannot publish."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from assurance import report
from eng import route, upstream

require = route.require
DESTINATIONS = ("rehearsal", "github-release", "nuget.org", "github-packages")


def target(key, version, destination, tags):
    """Reserve no name. Reject reuse of any stable version in the known history."""
    product = route.manifest()[key]
    require(destination in DESTINATIONS and route.candidate_version(key, version), "Invalid request")
    if destination == "rehearsal":
        return None
    prefix = product["tagPrefix"]
    if key == route.IMM:
        require(version == route.IMM_PREVIEW and destination == "github-release",
                "Immutability permits only its first GitHub pre-release")
        require(not any(t.startswith(prefix) for t in tags), "Review existing Immutability tags")
        return prefix + version
    require(not version.startswith("0."), "Development only")
    is_rc = destination == "github-packages"
    pattern = route.VERSION + (r"-rc\.[1-9][0-9]*" if is_rc else "")
    require(re.fullmatch(pattern, version), "Unexpected channel for this version")
    if key == route.SV:
        minimum = route.read(route.ROOT / route.SV_ROOT / "eng/products.json")[key]["invariantsMinimum"]
        require(re.fullmatch(route.VERSION, minimum) and not minimum.startswith("0."),
                "Check the released Invariants floor")
    known = [name[len(prefix):] for name in tags if name.startswith(prefix)]
    legacy = {route.SV: "StructuralView", route.VC: "ValueCollections"}
    if key in legacy:
        old = json.loads((route.ROOT / "eng/cutover.json").read_bytes(), object_pairs_hook=route.unique)
        frozen = old["assets"][legacy[key]]
        require(frozen and all(re.fullmatch("v" + route.VERSION + r"(?:-(?:alpha|rc)\.[1-9][0-9]*)?", s)
                               for s in frozen), "Review legacy tags")
        known.extend(name[1:] for name in frozen if "-" not in name)
    proposed = tuple(map(int, version.partition("-")[0].split(".")))
    for prior in known:
        require(re.fullmatch(route.VERSION, prior) and tuple(map(int, prior.split("."))) < proposed,
                f"Version conflict or unsupported tag for {key}: {prior}")
    return None if is_rc else prefix + version


def checked_main(key, commit, fetch=upstream.get):
    """A green workflow that only ran for an unrelated product is insufficient."""
    require(fetch("Immutive", "branches/main")["commit"]["sha"] == commit, "main has moved")
    path = f"actions/runs?event=push&branch=main&head_sha={commit}&per_page=100"
    runs = fetch("Immutive", path)
    require(runs["total_count"] == len(runs["workflow_runs"]), "Incomplete main CI list")
    run, = [r for r in runs["workflow_runs"] if r["path"] == ".github/workflows/products.yml"]
    require(run["head_sha"] == commit and run["head_repository"]["full_name"] == "Immutive/Immutive"
            and run["event"] == "push" and run["head_branch"] == "main"
            and run["status"] == "completed" and run["conclusion"] == "success", "Missing main CI")
    jobs = fetch("Immutive", f"actions/runs/{run['id']}/jobs?per_page=100")
    require(jobs["total_count"] == len(jobs["jobs"]), "Incomplete CI job list")
    products = (key, route.SV) if key == route.INV else (key,)
    for product in products:
        for system in ("ubuntu-latest", "windows-latest"):
            label = f"verify ({product}, {system})"
            job, = [j for j in jobs["jobs"] if j["name"] == label]
            require(job["conclusion"] == "success" and job["head_sha"] == commit, "Missing " + label)
    return f"{route.REPOSITORY}/actions/runs/{run['id']}"


def inventory(feed, commit):
    """Use exactly the same evidence and package checks as the integrated build."""
    files = report.render(feed, commit)
    entries = {key: [] for key in route.PRODUCTS}
    for row in json.loads(files["index.json"])["packages"]:
        entries[row["product"]].append(json.loads(files[row["json"]]))
    return entries


def package_diagnostics(packages, commit, output):
    """Run the product's offline SDK consumers on the exact staged analyzer."""
    # The workflow token is only needed for main CI checks, never by a consumer build.
    env = {k: v for k, v in os.environ.items() if k not in ("GH_TOKEN", "GITHUB_TOKEN")}
    subprocess.run([sys.executable, "-B", "eng/verify_package.py", packages.resolve(), commit, output.resolve()],
                   cwd=route.ROOT / route.ROOTS[route.IMM], check=True, env=env)
    return json.loads(output.read_bytes(), object_pairs_hook=route.unique)


def check_diagnostics(row):
    """Verify the recorded results without running code from a received bundle."""
    from products.Immutability.eng import verify_package as analyzer

    result = row.get("package_diagnostics")
    require(isinstance(result, dict) and result.get("passed") is True
            and row.get("checks", {}).get("package_diagnostics") == "pass"
            and result.get("repository") == route.REPOSITORY
            and all(result.get(k) == row[k] for k in ("id", "version", "commit", "sha256")),
            "Missing or stale package diagnostics")
    # Use the checked-out product's case matrix, not the bundle's own definition of success.
    cases = analyzer.EXPECTED
    counts = analyzer.counts(cases)
    runs = [dict(sdk=sdk, tfm=tfm, expected=cases, actual=cases, counts=counts)
            for sdk, tfm in analyzer.SDKS]
    require(runs and cases and result.get("sdks") == runs
            and result.get("totals") == {k: n * len(runs) for k, n in counts.items()},
            "Incomplete or failed SDK diagnostics")


def describe(folder, key, version, destination, commit, tags):
    spec = route.manifest()
    tag = target(key, version, destination, tags)
    metadata = route.candidate(spec, key, version, folder / "packages", commit, tag)
    quality = folder / "quality"
    names = {name + ".json" for name in spec[key]["packages"]}
    require(quality.is_dir() and not quality.is_symlink()
            and {f.name for f in quality.iterdir()} == names, "Unexpected quality evidence")
    hashes = {}
    for name in spec[key]["packages"]:
        path = quality / (name + ".json")
        require(path.is_file() and not path.is_symlink(), "Missing quality evidence")
        data = path.read_bytes()
        row = json.loads(data, object_pairs_hook=route.unique)
        digest = metadata["sha256"][f"{name}.{version}.nupkg"]
        require(row["product"] == key and row["id"] == name and row["version"] == version
                and row["commit"] == commit and row["stage"] == "candidate"
                and row["publication"] is False and row["sha256"] == digest, "Stale package evidence")
        if key == route.IMM:
            check_diagnostics(row)
        hashes[path.name] = sha256(data).hexdigest()
    return report.encode(dict(metadata, schema=1, destination=destination, quality=hashes,
                              repository=route.REPOSITORY, status="review-required"))


def verify(folder, expected, key, version, destination, commit, tags):
    require(folder.is_dir() and not folder.is_symlink()
            and {p.name for p in folder.iterdir()} == {"release.json", "quality", "packages"},
            "Unexpected release directory")
    manifest = folder / "release.json"
    require(manifest.is_file() and not manifest.is_symlink(), "Missing manifest")
    data = manifest.read_bytes()
    require(sha256(data).hexdigest() == expected, "Manifest differs from the workflow digest")
    require(describe(folder, key, version, destination, commit, tags) == data, "Bundle changed")


def prepare(feed, out, entries, key, version, destination, commit, tags):
    require(entries and all(row["version"] == version and row["product"] == key for row in entries),
            "Unexpected project version or product")
    require(not out.exists() and not out.is_symlink() and not out.resolve().is_relative_to(feed.resolve()),
            "Use a fresh output directory outside the feed")
    out.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=out.parent) as work:
        folder = Path(work) / "candidate"
        (folder / "packages").mkdir(parents=True)
        (folder / "quality").mkdir()
        for row in entries:
            name = row["id"]
            require(name in route.manifest()[key]["packages"], "Unexpected package")
            path = feed / f"{name}.{version}.nupkg"
            require(path.is_file() and not path.is_symlink(), "Missing package")
            data = path.read_bytes()
            require(sha256(data).hexdigest() == row["sha256"], "Feed changed after testing")
            (folder / "packages" / path.name).write_bytes(data)
            if key == route.IMM:
                target(key, version, destination, tags)
                result = package_diagnostics(folder / "packages", commit, Path(work) / "diagnostics.json")
                row = dict(row, package_diagnostics=result, checks=dict(row["checks"], package_diagnostics="pass"))
            (folder / "quality" / (name + ".json")).write_bytes(report.encode(row))
        manifest = describe(folder, key, version, destination, commit, tags)
        (folder / "release.json").write_bytes(manifest)
        digest = sha256(manifest).hexdigest()
        verify(folder, digest, key, version, destination, commit, tags)
        folder.rename(out)
    return digest


def release_notes(folder, expected, key, version, commit, tags):
    """Render a review copy only. The release manifest and assets stay byte-for-byte intact."""
    verify(folder, expected, key, version, "github-release", commit, tags)
    product = route.manifest()[key]
    title = product["packages"][0].removeprefix("Immutive.")
    prefix = product["tagPrefix"]
    prior = [t for t in tags if t.startswith(prefix) and re.fullmatch(route.VERSION, t[len(prefix):])]
    previous = max(prior, key=lambda t: tuple(map(int, t[len(prefix):].split("."))), default=None)
    lines = [
        f"# {title} {version}", "",
        "**下書き / Draft** · GitHub Release と NuGet.org の公開は未確認です。"
        " Publication on each channel must be verified separately.", "",
        "## 更新の判断 / Upgrade guide", "",
        "- 対象者と変更点 / Who benefits and what changed — …",
        "- 互換性・移行例 / Compatibility and migration example — …",
        "- 必要な依存版 / Minimum dependencies — …",
        "- 制約・未確認事項 / Limitations and unverified scenarios — …", "",
        "## 検証した候補 / Tested candidate", "",
        f"- Tag: `{prefix}{version}`",
        f"- [Source]({route.REPOSITORY}/tree/{commit}/{product['root']}) · `{commit}`",
    ]
    if version == route.IMM_PREVIEW:
        lines[2] = ("**下書き・プレリリース / Draft · Pre-release** · GitHub Releases の添付ファイルのみ。"
                    " GitHub Release assets only. No GitHub Packages or NuGet.org distribution.")
    if previous:
        lines.append(f"- [Compare from {previous}]({route.REPOSITORY}/compare/{previous}...{commit})")
    lines += [
        f"- `release.json` SHA-256: `{expected}`", "",
        "| Package | 候補の品質記録 / Candidate evidence |",
        "| --- | --- |",
    ]
    for name in product["packages"]:
        lines.append(f"| `{name}.{version}.nupkg` | `{name}.json` |")
    return "\n".join(lines)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("action", choices=("rehearse", "prepare", "verify", "notes"))
    p.add_argument("--commit", required=True)
    p.add_argument("--feed", type=Path)
    p.add_argument("--out", type=Path)
    p.add_argument("--product", choices=route.PRODUCTS)
    p.add_argument("--version")
    p.add_argument("--destination", choices=DESTINATIONS)
    p.add_argument("--digest")
    p.add_argument("--check-main", action="store_true", help="Require live product checks before handoff")
    args = p.parse_args()
    def git(*cmd):
        return subprocess.check_output(["git", *cmd], cwd=route.ROOT, text=True).strip()
    require(args.commit == git("rev-parse", "HEAD"), "Check out the exact source commit")
    tags = git("tag", "--list").splitlines()
    if args.check_main:
        require(args.action == "prepare" and args.product, "Expected a single product")
        print("PASS main", checked_main(args.product, args.commit))
    if args.action == "rehearse":
        require(args.feed and not any((args.out, args.product, args.destination, args.digest, args.version)),
                "Rehearsal takes only the commit and feed")
        with TemporaryDirectory() as temp:
            for key, rows in inventory(args.feed, args.commit).items():
                digest = prepare(args.feed, Path(temp) / key, rows, key, rows[0]["version"],
                                 "rehearsal", args.commit, tags)
                print(f"PASS rehearsal {key} files={len(rows)} SHA-256={digest}")
        return
    require(args.product and args.version and args.destination and args.out, "Incomplete request")
    request = (args.product, args.version, args.destination, args.commit, tags)
    if args.action == "notes":
        require(args.destination == "github-release" and args.digest and not args.feed,
                "Notes require the digest of a GitHub Release candidate")
        print(release_notes(args.out, args.digest, args.product, args.version, args.commit, tags))
        return
    if args.action == "prepare":
        require(args.feed and not args.digest, "Provide the tested feed")
        rows = inventory(args.feed, args.commit)[args.product]
        digest = prepare(args.feed, args.out, rows, *request)
    else:
        require(args.digest and not args.feed, "Provide the original manifest SHA-256")
        verify(args.out, args.digest, *request)
        digest = args.digest
    print(f"PASS {args.product} {args.version} {args.destination} {args.commit}")
    print(f"release.json SHA-256 {digest} (review required, publication disabled)")


if __name__ == "__main__":
    main()
