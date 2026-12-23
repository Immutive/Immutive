"""Read-only checks for the proposed cutover. A clean snapshot does not grant approval."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
from urllib.error import HTTPError
from urllib.request import urlopen
from zipfile import ZipFile

if __package__:
    from . import provenance, upstream
else:
    import provenance
    import upstream

HERE = Path(__file__).resolve().parent
SOURCES = ("StructuralView", "ValueCollections")
check = provenance.check


def read(name):
    return json.loads((HERE / name).read_bytes(), object_pairs_hook=provenance.unique)


def assets(path=HERE.parent / "evidence/legacy-assets.zip"):
    frozen = read("cutover.json")["assets"]
    tags = read("provenance.json")["imports"]
    check(set(frozen) == set(SOURCES), "Missing historical product")
    for repo in frozen:
        check(set(frozen[repo]) == set(tags[repo]["tags"]), f"Missing historical tag for {repo}")
    expected = {f"{repo}/{tag}/{name}": digest for repo, versions in frozen.items()
                for tag, files in versions.items() for name, digest in files.items()}
    check(path.is_file() and not path.is_symlink(), "Missing release archive")
    with ZipFile(path) as archive:
        check(len(archive.namelist()) == len(expected) == 19 and set(archive.namelist()) == expected.keys(),
                "Unexpected release inventory")
        check(sum(row.file_size for row in archive.infolist()) <= 16 * 1024**2, "Oversized archive")
        result = {}
        for name, digest in expected.items():
            data = archive.read(name)
            check(sha256(data).hexdigest() == digest, f"Historical asset mismatch: {name}")
            result[name] = data
    return result


def digest(repo, tag, name):
    # Never forward credentials to asset storage. Use only reviewed local names.
    check(repo in SOURCES and all(re.fullmatch(r"[A-Za-z0-9_.-]+", s) for s in (tag, name)),
          "Invalid public asset path")
    url = f"https://github.com/Immutive/{repo}/releases/download/{tag}/{name}"
    limit = 16 * 1024 * 1024
    with urlopen(url, timeout=45) as response:
        data = response.read(limit + 1)
    check(len(data) <= limit, "Asset exceeds review limit")
    return sha256(data).hexdigest()


def releases(repo, tags, assets, fetch, hash_asset):
    refs = fetch(repo, "git/matching-refs/tags/")
    actual = {item["ref"]: item["object"] for item in refs}
    check(len(actual) == len(refs) and set(actual) == {"refs/tags/" + t for t in tags},
          f"{repo} tag set changed")
    rows = fetch(repo, "releases?per_page=100")
    check(len(rows) == len(tags) and set(tags) == set(assets) == {r["tag_name"] for r in rows},
          f"{repo} release list changed")
    for row in rows:
        tag = row["tag_name"]
        check(not row["draft"], f"{repo} {tag} now a draft")
        ref = actual["refs/tags/" + tag]
        if "annotation" in tags[tag]:
            note = tags[tag]["annotation"]
            check(ref["type"] == "tag" and ref["sha"] == note, f"{repo} {tag} annotation changed")
            ref = fetch(repo, "git/tags/" + note)["object"]
        check(ref["type"] == "commit" and ref["sha"] == tags[tag]["target"],
              f"{repo} {tag} target changed")
        found = {a["name"]: a["digest"] for a in row["assets"]}
        expected = assets[tag]
        check(expected and len(row["assets"]) == len(expected)
              and found == {k: "sha256:" + v for k, v in expected.items()},
              f"{repo} {tag} asset inventory changed")
        for name, pinned in expected.items():
            check(hash_asset(repo, tag, name) == pinned, f"{repo} {tag} {name} download changed")
        print(f"PASS {repo} {tag} target and {len(expected)} downloaded assets")


def rules(repo, fetch):
    branch = fetch(repo, "branches/main")
    branch_checks = branch.get("protection", {}).get("required_status_checks", {})
    items = fetch(repo, "rulesets?per_page=100")
    check(len(items) < 100, "Review ruleset pagination")
    active = [fetch(repo, "rulesets/" + str(r["id"])) for r in items if r["enforcement"] == "active"]
    scope = {"~DEFAULT_BRANCH"}
    if repo == "StructuralView":
        scope.add("refs/heads/sv-pages-archive")
    check(len(active) == 1 and active[0]["target"] == "branch"
          and sorted(active[0]["conditions"]["ref_name"]["include"]) == sorted(scope)
          and not active[0]["conditions"]["ref_name"]["exclude"]
          and sorted(r["type"] for r in active[0]["rules"]) == ["deletion", "non_fast_forward"],
          f"{repo} review changes in protections before proceeding")
    check(not branch_checks.get("contexts") and not branch_checks.get("checks"),
          f"{repo} review required checks")
    print(f"PASS {repo} ruleset {active[0]['id']} deletion and non-fast-forward protections")
    return branch["commit"]["sha"]


def inspect(fetch=upstream.get, hash_asset=digest):
    frozen = read("cutover.json")
    origin = read("provenance.json")["imports"]
    pins = read("upstream.json")
    for repo in SOURCES:
        check(rules(repo, fetch) == pins[repo]["main"], f"{repo} head changed")
        check(not upstream.compare(repo, pins[repo], fetch), f"{repo} open work changed")
        issues = fetch(repo, "issues?state=open&per_page=100")
        actual = {str(i["number"]): (i.get("milestone") or {}).get("title")
                  for i in issues if "pull_request" not in i}
        check(actual == frozen["milestones"][repo], f"{repo} milestone mapping changed")
        if repo == "StructuralView":
            drafts = fetch(repo, "pulls?state=open&per_page=100")
            check(all(p["draft"] for p in drafts) and
                  {str(p["number"]): p["head"]["sha"] for p in drafts} == frozen["drafts"],
                  "Reconcile pending StructuralView work")
        releases(repo, origin[repo]["tags"], frozen["assets"][repo], fetch, hash_asset)
    check(rules("Immutive", fetch) == frozen["main"], "Refresh destination main and repeat all checks")
    check(not fetch("Immutive", "git/matching-refs/tags/"), "Review destination tags for collisions")
    check(not upstream.compare(".github", pins[".github"], fetch), "Reconcile policy changes")
    print("PASS snapshot. HOLD cutover, distribution, host changes and retirement of legacy CI.")


def observe(fetch=upstream.get):
    for path, field in (("pages", "build_type"), ("environments", "total_count")):
        try:
            value = fetch("Immutive", path)[field]
        except (HTTPError, KeyError) as error:
            print(f"UNVERIFIED {path} ({getattr(error, 'code', 'unknown')})")
        else:
            print(f"INFO {path} {field}={value}. Ownership and approval still require review.")


def retained(fetch=upstream.get, hash_asset=digest):
    """Recheck historical releases without freezing new development at its pre-merge SHA."""
    data = read("upstream.json")
    record = read("provenance.json")
    frozen = read("cutover.json")
    upstream.verify_imports(data, record)
    data = upstream.reviewed_notices(data, fetch)
    check(not upstream.monitor(data, fetch), "Review legacy product changes")
    for repo in SOURCES:
        check(rules(repo, fetch) == data[repo]["main"], f"{repo} head changed")
        releases(repo, record["imports"][repo]["tags"], frozen["assets"][repo], fetch, hash_asset)
    archive = fetch("StructuralView", "branches/sv-pages-archive")["commit"]["sha"]
    check(archive == "8c78cbcb2a141e0f4ad2e3cabb6bcfa68e84597dc258b6f2ee0d55b393e679b7",
          "Repeat Pages recovery on the current archive before retirement")
    destination(fetch)


def destination(fetch=upstream.get):
    frozen = read("cutover.json")
    rules("Immutive", fetch)
    old_names = {"refs/tags/" + tag for tags in frozen["assets"].values() for tag in tags}
    check(not old_names.intersection(item["ref"] for item in fetch("Immutive", "git/matching-refs/tags/")),
          "Do not recreate historical unprefixed tags on the destination")
    print("PASS destination protections and tag namespace")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--legacy", action="store_true", help="Also inspect the old repositories before removal")
    mode.add_argument("--before-cutover", action="store_true", help="Compare the frozen pre-migration state")
    args = parser.parse_args()
    observe()
    if args.before_cutover:
        inspect()
    elif args.legacy:
        retained()
    else:
        provenance.history(provenance.manifest())
        upstream.verify_imports(read("upstream.json"), provenance.manifest())
        print(f"PASS {len(assets())} historical release assets and all tag targets")
        destination()
