"""Read-only audit of legacy product repositories after development moves to the monorepo."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from urllib.request import Request, urlopen

if __package__:
    from . import provenance
else:
    import provenance

HERE = Path(__file__).resolve().parent
REPOS = (*provenance.SOURCES, ".github")


def get(repo, path):
    headers = {"Accept": "application/vnd.github+json"}
    if os.getenv("GH_TOKEN"):
        headers["Authorization"] = "Bearer " + os.environ["GH_TOKEN"]
    url = f"https://api.github.com/repos/Immutive/{repo}/{path}"
    with urlopen(Request(url, headers=headers), timeout=15) as response:
        return json.load(response)


def compare(repo, expected, fetch=get):
    if repo not in REPOS:
        raise ValueError(repo)
    live = fetch(repo, "branches/main")["commit"]["sha"]
    found = {"issues": set(), "pulls": set()}
    for page in range(1, 21):
        batch = fetch(repo, f"issues?state=open&per_page=100&page={page}")
        for item in batch:
            found["pulls" if "pull_request" in item else "issues"].add(item["number"])
        if len(batch) < 100:
            break
    else:
        raise ValueError("Unbounded upstream, check pagination")
    delta = {}
    if live != expected["main"]:
        delta["main"] = live
    for key in found:
        old = set(expected[key])
        if old != found[key]:
            delta[key] = {"new": sorted(found[key] - old), "closed": sorted(old - found[key])}
    return delta


def verify_imports(data, source, root=HERE.parent):
    """The migration parents stay fixed. Each later adoption must be present in HEAD."""
    if set(data) != set(REPOS):
        raise ValueError("Missing source")
    if provenance.git("rev-parse", "--is-shallow-repository", root=root) != "false":
        raise ValueError("Upstream audit requires fetch-depth 0")
    for repo in provenance.SOURCES:
        parent = source["imports"][repo]["head"]
        adopted = data[repo]["main"]
        for commit in (parent, adopted):
            if not isinstance(commit, str) or not re.fullmatch("[0-9a-f]{64}", commit):
                raise ValueError(f"Expected full commit ID for {repo}")
        for ancestor, descendant in ((parent, adopted), (adopted, "HEAD")):
            try:
                provenance.git("merge-base", "--is-ancestor", ancestor, descendant, root=root)
            except subprocess.CalledProcessError as error:
                raise ValueError(f"{repo}: cannot verify {ancestor} as ancestor of {descendant}") from error


def monitor(data, fetch=get):
    # The frozen .github entry is only for cutover.py. The organization audits
    # the adopted policy on its own schedule, independently of product history.
    blocked = False
    for repo in provenance.SOURCES:
        delta = compare(repo, data[repo], fetch)
        attention = "main" in delta
        for kind in ("issues", "pulls"):
            if kind not in delta:
                continue
            attention |= bool(delta[kind]["new"])
            # The open list alone cannot distinguish a closure from a transfer,
            # a truncated response or a lost reference. Confirm the original ID.
            for number in delta[kind]["closed"]:
                row = fetch(repo, f"issues/{number}")
                if (row["number"] != number or row["state"] != "closed"
                        or row["repository_url"] != f"https://api.github.com/repos/Immutive/{repo}"
                        or ("pull_request" in row) != (kind == "pulls")):
                    raise ValueError(f"Unverified closure: {repo}#{number}")
        print(repo, "REVIEW" if attention else "PASS", json.dumps(delta) if delta else "")
        blocked |= attention
    return int(blocked)


def reviewed_notices(data, fetch=get):
    """Keep imported history immutable. Accept only the reviewed legacy notices on top."""
    pins = json.loads((HERE / "notices.json").read_bytes(), object_pairs_hook=provenance.unique)
    if set(pins) != set(provenance.SOURCES):
        raise ValueError("Missing legacy notice")
    result = data.copy()
    for repo, pin in pins.items():
        pr = fetch(repo, f"pulls/{pin['pull']}")
        if not (pr["merged"] and pr["base"]["ref"] == "main"
                and pr["head"]["sha"] == pin["head"] and re.fullmatch("[0-9a-f]{64}", pr["merge_commit_sha"])):
            raise ValueError(f"{repo}: legacy notice not merged as reviewed")
        merge = fetch(repo, "git/commits/" + pr["merge_commit_sha"])
        if not (merge["sha"] == pr["merge_commit_sha"] and merge["tree"]["sha"] == pin["tree"]
                and [p["sha"] for p in merge["parents"]] == [data[repo]["main"], pin["head"]]):
            raise ValueError(f"{repo}: unexpected legacy notice tree or history")
        result[repo] = dict(data[repo], main=merge["sha"])
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--legacy", action="store_true", help="Also reconcile live branches before retirement")
    args = parser.parse_args()
    data = json.loads((HERE / "upstream.json").read_bytes(), object_pairs_hook=provenance.unique)
    verify_imports(data, provenance.manifest())
    if args.legacy:
        return monitor(reviewed_notices(data))
    print("PASS import ancestry for both legacy repositories (local Git objects)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
