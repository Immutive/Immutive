"""Read-only migration drift audit. Do not run with a credential that can publish."""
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


def main():
    data = json.loads((HERE / "upstream.json").read_bytes(), object_pairs_hook=provenance.unique)
    verify_imports(data, provenance.manifest())
    changes = 0
    for repo in REPOS:
        delta = compare(repo, data[repo])
        print(repo, json.dumps(delta) if delta else "PASS")
        changes += bool(delta)
    return int(changes > 0)


if __name__ == "__main__":
    sys.exit(main())
