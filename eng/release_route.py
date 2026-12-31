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
from assurance import profiles, report
from assurance.inventory import check as check_inventory
from eng import route

require = route.require
DESTINATIONS = ("rehearsal", "github-release", "nuget.org", "github-packages")


def target(key, version, destination, tags):
    """Reserve no name. Reject reuse or regression in the known product history."""
    product = route.manifest()[key]
    require(destination in DESTINATIONS and route.candidate_version(key, version), "Invalid request")
    if destination == "rehearsal":
        return None
    prefix = product["tagPrefix"]
    require(route.tag_version(key, version), "Invalid release version")
    is_rc = destination == "github-packages"
    stable = "-" not in version
    if key == route.STATE_MACHINES:
        require(destination == "github-release" and version == "1.0.0-rc.1",
                "Only StateMachines 1.0.0-rc.1 may use GitHub Releases. Registries are disabled.")
    if key == route.PURITY:
        require(destination == "github-release" and version in {"1.0.0", "1.1.0-alpha.1", "1.1.0-alpha.2", "1.1.0-alpha.3"},
                "Only Purity 1.0.0, 1.1.0-alpha.1, 1.1.0-alpha.2 and 1.1.0-alpha.3 may use GitHub Releases. Registries are disabled.")
    if key == route.ROLLING:
        require(destination == "github-release" and version == "1.0.0-alpha.1",
                "Only RollingStatistics 1.0.0-alpha.1 may use GitHub Releases. Registries are disabled.")
    if key == route.IMM:
        require(destination == "github-release" and (not stable or version in {"1.0.0", "1.0.1", "1.1.0"}),
                "Only Immutability 1.0.0, 1.0.1, 1.1.0 and prereleases may use GitHub Releases. Registries are disabled.")
    if destination != "github-release" or stable:
        require(not version.startswith("0."), "Development only")
        pattern = route.VERSION + (r"-rc\." + route.PRERELEASE_NUMBER if is_rc else "")
        require(re.fullmatch(pattern, version), "Unexpected channel for this version")
    if key == route.SV:
        minimum = route.read(route.ROOT / route.SV_ROOT / "eng/products.json")[key]["invariantsMinimum"]
        require(route.tag_version(route.INV, minimum), "Check the Invariants floor")
        if stable or is_rc:
            require(re.fullmatch(route.VERSION, minimum) and not minimum.startswith("0."),
                    "Check the released Invariants floor")
    known = {name[len(prefix):] for name in tags if name.startswith(prefix)}
    legacy = {route.SV: "StructuralView", route.VC: "ValueCollections"}
    if key in legacy:
        old = json.loads((route.ROOT / "eng/cutover.json").read_bytes(), object_pairs_hook=route.unique)
        frozen = old["assets"][legacy[key]]
        require(frozen and all(re.fullmatch("v" + route.TAG_VERSION, s) for s in frozen), "Review legacy tags")
        known.update(name[1:] for name in frozen)
    proposed = route.version_order(version)
    for prior in known:
        require(route.tag_version(key, prior) and route.version_order(prior) < proposed,
                f"Version conflict or unsupported tag for {key}: {prior}")
    return None if is_rc else prefix + version

def inventory(feed, commit):
    """Use exactly the same evidence and package checks as the integrated build."""
    files = report.render(feed, commit)
    entries = {key: [] for key in route.PRODUCTS}
    for row in json.loads(files["index.json"])["packages"]:
        entries[row["product"]].append(json.loads(files[row["json"]]))
    return entries


def package_diagnostics(packages, commit, output):
    """Run the product's offline SDK consumers on the exact staged analyzer."""
    # The workflow token is only needed for GitHub API calls, never by a consumer build.
    env = {k: v for k, v in os.environ.items() if k not in ("GH_TOKEN", "GITHUB_TOKEN")}
    subprocess.run([sys.executable, "-B", "eng/verify_package.py", packages.resolve(), commit, output.resolve()],
                   cwd=route.ROOT / route.ROOTS[route.IMM], check=True, env=env)
    return json.loads(output.read_bytes(), object_pairs_hook=route.unique)


def check_candidate(row, *, diagnostics=False):
    """A matching manifest alone does not establish which checks actually ran."""
    check_record(row, diagnostics=diagnostics)
    if diagnostics:
        check_diagnostics(row)


def check_record(row, *, diagnostics):
    expected = report.candidate_checks()
    if diagnostics:
        expected["package_diagnostics"] = "pass"
    require(type(row.get("schema")) is int and row["schema"] == 1
            and row.get("checks") == expected
            and ("package_diagnostics" in row) == diagnostics, "Invalid candidate checks")
    locations = report.candidate_locations(row["id"], row["version"], row["commit"])
    for field, expected_location in locations.items():
        require(row.get(field) == expected_location, f"Invalid candidate location for {row['id']}: {field}")


def check_diagnostics(row):
    """Verify the recorded results without running code from a received bundle."""
    from products.Immutability.eng import verify_package as analyzer

    # Never accept a supplied definition of success in the release path.
    check_runs(row, analyzer.SDKS, analyzer.EXPECTED, analyzer.counts(analyzer.EXPECTED))


def check_runs(row, sdks, cases, counts):
    result = row.get("package_diagnostics")
    require(isinstance(result, dict) and result.get("passed") is True
            and row.get("checks", {}).get("package_diagnostics") == "pass"
            and result.get("repository") == route.REPOSITORY
            and all(result.get(k) == row[k] for k in ("id", "version", "commit", "sha256")),
            "Missing or stale package diagnostics")
    runs = [dict(sdk=sdk, tfm=tfm, expected=cases, actual=cases, counts=counts)
            for sdk, tfm in sdks]
    require(runs and cases and result.get("sdks") == runs
            and result.get("totals") == {k: n * len(runs) for k, n in counts.items()}
            and all(type(n) is int for n in result["totals"].values())
            and all(type(n) is int for run in result["sdks"] for n in run["counts"].values()),
            "Incomplete or failed SDK diagnostics")


def describe(folder, key, version, destination, commit, tags):
    spec = route.manifest()
    tag = target(key, version, destination, tags)
    metadata = route.candidate(spec, key, version, folder / "packages", commit, tag)
    quality = folder / "quality"
    names = {name + ".json" for name in spec[key]["packages"]}
    require(quality.is_dir() and not quality.is_symlink()
            and {f.name for f in quality.iterdir()} == names, "Unexpected quality evidence")
    catalog = profiles.load(spec, commit)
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
        check_candidate(row, diagnostics=key == route.IMM)
        profiles.check(row, catalog)
        check_inventory(row, folder / "packages" / f"{name}.{version}.nupkg")
        hashes[path.name] = sha256(data).hexdigest()
    return report.encode(dict(metadata, schema=1, destination=destination, quality=hashes,
                              repository=route.REPOSITORY, status="tested"))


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
    require(all(row.get("commit") == commit for row in entries), "Stale candidate commit")
    require(not out.exists() and not out.is_symlink() and not out.resolve().is_relative_to(feed.resolve()),
            "Use a fresh output directory outside the feed")
    spec = route.manifest()
    catalog = profiles.load(spec, commit)
    out.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=out.parent) as work:
        folder = Path(work) / "candidate"
        (folder / "packages").mkdir(parents=True)
        (folder / "quality").mkdir()
        for row in entries:
            check_candidate(row)
            name = row["id"]
            require(name in spec[key]["packages"], "Unexpected package")
            profiles.check(row, catalog)
            path = feed / f"{name}.{version}.nupkg"
            require(path.is_file() and not path.is_symlink(), "Missing package")
            data = path.read_bytes()
            require(sha256(data).hexdigest() == row["sha256"], "Feed changed after testing")
            staged = folder / "packages" / path.name
            staged.write_bytes(data)
            check_inventory(row, staged)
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


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("action", choices=("rehearse", "prepare", "verify"))
    p.add_argument("--commit", required=True)
    p.add_argument("--feed", type=Path)
    p.add_argument("--out", type=Path)
    p.add_argument("--product", choices=route.PRODUCTS)
    p.add_argument("--version")
    p.add_argument("--destination", choices=DESTINATIONS)
    p.add_argument("--digest")
    args = p.parse_args()
    def git(*cmd):
        return subprocess.check_output(["git", *cmd], cwd=route.ROOT, text=True).strip()
    require(args.commit == git("rev-parse", "HEAD"), "Check out the exact source commit")
    tags = git("tag", "--list").splitlines()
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
