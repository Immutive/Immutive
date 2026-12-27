"""Index published monorepo releases by product, using a full checkout with tags."""
import argparse
from itertools import count
import json
from pathlib import Path
import re
from subprocess import CalledProcessError, check_output
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import provenance, route
from eng.provenance import git
from eng.route import require


def _order(version):
    # Stable versions remain the default even when a newer pre-release exists.
    return "-" not in version, route.version_order(version, legacy_preview=True)


def catalog(versions: dict[str, str], *, legacy=False) -> dict:
    ordered = sorted(versions, key=_order, reverse=True)
    # Validate every release above, even those that only have redirects and evidence.
    retained = {}
    for version in ordered:
        if "-" not in version:
            retained.setdefault(version.split(".")[0], version)
    if not legacy:
        ordered = list(retained.values())
    latest = next(iter(retained.values()), None)
    return {"latest": latest, "versions": ordered + ["next"]}


def _releases():
    for page in count(1):
        rows = json.loads(check_output(["gh", "api", f"repos/Immutive/Immutive/releases?per_page=100&page={page}"]))
        require(isinstance(rows, list), "Invalid GitHub release list")
        for row in rows:
            require(isinstance(row, dict) and isinstance(row.get("draft"), bool), "Invalid GitHub release")
            if not row["draft"]:
                yield row
        if len(rows) < 100:
            return


def published(main: str) -> dict[str, dict[str, str]]:
    require(re.fullmatch(route.SHA, main) and git("rev-parse", "--verify", main + "^{commit}") == main,
            "Expected full main commit ID")
    require(git("rev-parse", "--is-shallow-repository") == "false", "Fetch the full history and tags")
    # Use the primary package name. Invariants shares its source root with StructuralView.
    products = route.manifest()
    names = {key: product["packages"][0].split(".")[1] for key, product in products.items()}
    result = {name: {} for name in names.values()}
    refs = git("for-each-ref", "--format=%(refname:strip=2) %(objectname)", "refs/tags/")
    tags = dict(line.split() for line in refs.splitlines())
    historical = {name.lower() + "/" + tag: record["archive"]
                  for name, product in provenance.manifest()["imports"].items()
                  for tag, record in product["tags"].items()}
    require(len(historical) == 9, "Incomplete historical release inventory")
    seen = set()
    for release in _releases():
        tag = release.get("tag_name")
        require(isinstance(tag, str) and tag, "Missing release tag")
        key = tag.partition("/")[0].casefold()
        if key not in products:
            continue
        prefix = products[key]["tagPrefix"]
        require(tag.startswith(prefix), f"Invalid product tag: {tag}")
        require(tag not in seen, f"Duplicate release: {tag}")
        seen.add(tag)
        require(tag in tags, f"Missing release tag: {tag}")
        try:
            commit = git("rev-parse", "--verify", tags[tag] + "^{commit}")
            # Imported releases predate the monorepo generator and retain their original channels.
            if tag in historical:
                require(commit == historical[tag], f"Historical release tag moved: {tag}")
                continue
            version = tag[len(prefix):]
            stable, _ = _order(version)
            require(release.get("prerelease") is (not stable), f"Wrong release channel: {tag}")
            git("merge-base", "--is-ancestor", commit, main)
        except CalledProcessError as error:
            raise ValueError(f"Release tag is not a commit on main: {tag}") from error
        result[names[key]][version] = commit
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--main", required=True)
    parser.add_argument("--cache-index", type=Path)
    args = parser.parse_args()
    rows = published(args.main)
    if args.cache_index:
        builds = {name: {v: items[v] for v in catalog(items)["versions"] if v != "next"}
                  for name, items in rows.items()}
        args.cache_index.write_text(json.dumps(builds, sort_keys=True), encoding="utf-8")
    print(json.dumps(rows, sort_keys=True))
