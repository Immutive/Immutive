"""Reconcile immutable historical records with their new work items. GET only."""
from hashlib import sha256
import json
from pathlib import Path
import re

if __package__:
    from . import upstream
else:
    import upstream

HERE = Path(__file__).resolve().parent
ORG = 'https://github.com/Immutive/'
MONO = ORG + 'Immutive/issues/'


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read(name):
    return json.loads((HERE / name).read_bytes(), object_pairs_hook=upstream.provenance.unique)


def digest(text):
    return sha256(text.encode('utf-8')).hexdigest()


def mapping(rows):
    pins, frozen = read("upstream.json"), read("cutover.json")
    sources = {(r, n) for r in upstream.provenance.SOURCES
               for key in ("issues", "pulls") for n in pins[r][key]} | {(".github", 7)}
    actual = {(r['source'], r['number']) for r in rows}
    require(actual == sources and len(actual) == len(rows), "Missing, extraneous or duplicate source")
    targets = [r["to"] for r in rows if "head" not in r]
    require(len(set(targets)) == len(targets) == 13, "Issue target reused")
    links = {}
    seen = set()
    for row in rows:
        repo, number, to = row["source"], row["number"], row["to"]
        require(type(to) is int and to > 0, "Invalid target")
        draft = repo == 'StructuralView' and number in pins[repo]['pulls']
        require(draft == ('head' in row), "Wrong record type")
        if draft:
            require(frozen["drafts"][str(number)] == row['head'], "Unreviewed prototype")
        for c in row["comments"]:
            require(c['id'] not in seen, 'Reused comment')
            seen.add(c['id'])
        links[repo, number] = to
    require(len(seen) == 50, 'Expected all 50 source comments')
    for pr, issue in ((270, 269), (273, 271), (274, 272)):
        require(links['StructuralView', pr] == links['StructuralView', issue], 'Wrong prototype target')
    return links


def verify(row, fetch, target=None):
    repo, number, to = row['source'], row['number'], row['to']
    pr = 'head' in row
    source_url = f"{ORG}{repo}/{'pull' if pr else 'issues'}/{number}"
    target_url = MONO + str(to)
    src = fetch(repo, f"issues/{number}")
    require(src["html_url"] == source_url and ('pull_request' in src) == pr, 'Source moved')
    if target is not None:
        require(target["html_url"] == target_url and "pull_request" not in target and source_url in target["body"],
                f"Missing reference to {source_url} on {target_url}")
    require(src['state'] == 'closed', f'Reconcile reopened work on {source_url}')
    text = src["body"]
    prefix = "> **移管先**　[Immutive/Immutive #" + str(to) + "](" + target_url + ")。以後の作業と判定はこちらに記録します。以下は移行時の原記録です。\n\n"
    if pr:
        prefix += "Decision 試作は未統合のまま保存。続きは " + target_url + " で評価します。\n\n"
    require(text.startswith(prefix), f"Missing backlink on {source_url}")
    original = text.removeprefix(prefix)
    require(digest(original) == row["body"], f"Original text changed on {source_url}")
    require(len(re.findall(r"^- \[ \] ", original, re.M)) == row["openChecks"], "Checklist changed")
    require(src["comments"] == len(row["comments"]), f"Review new comments on {source_url}")
    if src["comments"]:
        comments = fetch(repo, f"issues/{number}/comments?per_page=100")
        require([{"id": c["id"], "hash": digest(c["body"])} for c in comments] == row["comments"]
                and all(c['html_url'] == source_url + f"#issuecomment-{c['id']}" for c in comments)
                and (target is None or all(c['html_url'] in target['body'] for c in comments)), f"Comment evidence changed on {source_url}")
    if pr:
        p = fetch(repo, f'pulls/{number}')
        require(not p["merged"] and p['head']['sha'] == row['head'] and (target is None or row['head'] in target['body'])
                and p['review_comments'] == 0 and not fetch(repo, f'pulls/{number}/reviews?per_page=100'),
                f"Review prototype changes on {source_url}")


def records():
    return read("../evidence/legacy-transfers.json")


def audit_records(saved, targets=None):
    """Validate the original records with the pre-existing hashes, even after removal of the source."""
    used = set()

    def local(repo, path):
        require(path in saved.get(repo, {}), f"Missing historical record {repo}/{path}")
        used.add((repo, path))
        return saved[repo][path]

    rows = read("handover.json")
    mapping(rows)
    for row in rows:
        if row["source"] in upstream.provenance.SOURCES:
            verify(row, local, None if targets is None else targets[row["to"]])
    require(set(saved) == set(upstream.provenance.SOURCES) and
            used == {(repo, path) for repo in saved for path in saved[repo]}, "Unexpected historical records")


def check(fetch=upstream.get, *, legacy=False):
    rows = read("handover.json")
    links = mapping(rows)
    targets = {to: fetch('Immutive', f'issues/{to}') for to in sorted(set(links.values()))}
    audit_records(records(), targets)
    for row in rows:
        if legacy or row["source"] == ".github":
            verify(row, fetch, targets[row['to']])
    print(f"PASS {len(rows)} sources, {len(targets)} targets, 50 comments, 3 prototype heads. No writes.")


if __name__ == "__main__":
    import argparse
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--legacy", action="store_true", help="Also compare the live old repositories before removal")
    check(legacy=cli.parse_args().legacy)
