"""Read-only migration drift audit. Do not run with a credential that can publish."""
import json
import os
from pathlib import Path
import sys
from urllib.request import Request, urlopen

HERE = Path(__file__).resolve().parent
REPOS = ("StructuralView", "ValueCollections", ".github")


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


def main():
    data = json.loads((HERE / "upstream.json").read_bytes())
    source = json.loads((HERE / "provenance.json").read_bytes())
    if set(data) != set(REPOS):
        raise ValueError("Missing source")
    changes = 0
    for repo in REPOS:
        if repo in source["imports"] and data[repo]["main"] != source["imports"][repo]["head"]:
            raise ValueError(f"Reconcile the new import first: {repo}")
        delta = compare(repo, data[repo])
        print(repo, json.dumps(delta) if delta else "PASS")
        changes += bool(delta)
    return int(changes > 0)


if __name__ == "__main__":
    sys.exit(main())
