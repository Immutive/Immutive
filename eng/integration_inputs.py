"""Select changed sites and read the last verified Pages tree. No Git writes."""
import json
import os
from pathlib import Path
import re
import subprocess
import sys

if __package__:
    from .route import OFFLINE_CHECKS, SHA, documentation
else:
    from route import OFFLINE_CHECKS, SHA, documentation

SV, INV, VC, IMM, PURITY = SITES = ("StructuralView", "Invariants", "ValueCollections", "Immutability", "Purity")
ALL = frozenset(SITES)
# Guides are assembled with the shared portal even when all versioned trees are reusable.
GUIDES = "guides"
# No Pages build reads these standalone experiments.
# Keep new directories and the applications themselves on the full-build path.
RESEARCH = tuple(f"docs/experiments/{name}/" for name in (
    "contract-analysis", "interning", "ownership", "semantic-collections",
    "validated-updates", "value-sequences"))


def affected(pairs):
    """With --no-renames, a move affects both paths. Unknown changes rebuild all sites."""
    if not pairs or len(pairs) % 2:
        return ALL
    sites = set()
    for status, path in zip(pairs[::2], pairs[1::2]):
        if status not in ("A", "M", "D") or "\\" in path or any(p in ("", ".", "..") for p in path.split("/")):
            return ALL
        if status != "D" and path in OFFLINE_CHECKS:
            continue
        # Workflow Lab shares the StateMachines library and example rules.
        if path.startswith(("products/StateMachines/src/", "products/StateMachines/samples/Workflows/",
                            "products/StateMachines/Directory.Build.")):
            return ALL
        root, _, sub = path.partition("/")
        name, _, item = sub.partition("/")
        if root == "products" and name not in ALL and item.endswith(".md") and item != "AGENTS.md":
            if item == "README.md" and status != "M":
                return ALL  # Membership can change the product menu on every development page.
            sites.add(GUIDES)
            continue
        # Implementation-only changes here have their own product checks.
        if documentation(path) or path.startswith(RESEARCH) or path.startswith(
                ("checks/Immutability/", "products/RollingStatistics/", "checks/Purity/",
                 "checks/Optimize/", "products/Optimize/", "products/StateMachines/", "products/Memoization/",
                 "products/Interning/", "products/SemanticCollections/")):
            continue
        if root != "products" or name not in ALL or not item:
            return ALL
        if name == SV:
            # The downloadable source.zip includes all of StructuralView, including Invariants.
            sites.add(SV)
            if item.startswith(("src/Immutive.Invariants", "src/Inputs/", "Directory.")):
                sites.add(INV)
        elif not item.startswith(("tests/", "benchmarks/", "eng/")) and item != "AGENTS.md":
            sites.add(name)
    return sites


def valid(value):
    return isinstance(value, str) and re.fullmatch(SHA, value) and value.strip("0")


def diff(base, head):
    if not valid(base) or not valid(head):
        return ALL
    result = subprocess.run(["git", "diff", "--no-ext-diff", "--no-renames", "--name-status",
                             "-z", base, head, "--"], stdout=subprocess.PIPE)
    if result.returncode or not result.stdout.endswith(b"\0"):
        return ALL
    return affected([os.fsdecode(x) for x in result.stdout.split(b"\0")[:-1]])


def git(*args):
    return subprocess.check_output(["git", *args]).decode("utf-8").strip()


def previous():
    ref = "refs/remotes/origin/gh-pages"
    lease = git("for-each-ref", "--format=%(objectname)", ref)
    if not lease:
        return "", None
    # Never overwrite an unrelated branch, including on a manual recovery run.
    if not valid(lease) or git("rev-list", "--parents", "-1", lease) != lease:
        raise ValueError("Expected one parentless gh-pages commit")
    marker = re.fullmatch(f"Immutive Pages ({SHA})", git("show", "-s", "--format=%s", lease))
    if not marker:
        raise ValueError("Unrecognized gh-pages owner")
    return lease, marker[1]


def reusable(lease, source, head, fetch):
    """Trust the live manifest. A later build may include several main pushes."""
    raw = git("show", lease + ":portal.json")
    status, live = fetch()
    if status != 200 or raw != live.strip():
        return set()
    data = json.loads(raw)
    if data["mode"] != "pages" or data["commit"] != source or set(data["nextCommits"]) != ALL:
        return set()
    def ancestor(old, new):
        return valid(old) and subprocess.run(["git", "merge-base", "--is-ancestor", old, new]).returncode == 0
    if not ancestor(source, head):
        return set()
    clean = set()
    for name, origin in data["nextCommits"].items():
        if ancestor(origin, source) and (origin == head or name not in diff(origin, head)):
            clean.add(name)
    return clean


def outputs(event, base, head):
    current = diff(base, head) if event in ("push", "pull_request") else ALL
    if not current and event == "pull_request":
        return dict(site=False, sv=False, lease="", reuse="")
    lease, source = previous()
    # Catch up if a preceding main build lost a race or failed before publishing.
    if event == "push":
        if source is None:
            current = ALL
        elif source != head:
            current = current | diff(source, head)
    reuse = set()
    if source and current and current != ALL:
        sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "portal"))
        from live import get, PROJECT_URL
        try:
            reuse = reusable(lease, source, head, lambda: get(PROJECT_URL + "portal.json")) - current
        except (OSError, KeyError, TypeError, ValueError, subprocess.CalledProcessError) as error:
            print(f"Rebuilding after unavailable Pages state ({type(error).__name__})", file=sys.stderr)
    return dict(site=bool(current),
                sv=bool(current) and SV not in reuse, lease=lease, reuse=" ".join(sorted(reuse)))


def extract(lease, target):
    """Export only regular, non-hidden blobs from the pinned commit. Never check out its code."""
    if not valid(lease) or target.exists():
        raise ValueError("Invalid snapshot or existing target")
    rows = git("ls-tree", "-rz", lease).split("\0")[:-1]
    for row in rows:
        mode, _, name = row.partition("\t")
        if (not mode.startswith("100644 blob ") or "\\" in name or
                any(not p or p.startswith(".") for p in name.split("/"))):
            raise ValueError("Unsafe Pages tree")
    target.mkdir(parents=True)
    with subprocess.Popen(["git", "-c", "core.autocrlf=false", "archive", "--format=tar", lease], stdout=subprocess.PIPE) as archive:
        subprocess.run(["tar", "-xf", "-", "-C", str(target)], stdin=archive.stdout, check=True)
        if archive.wait():
            raise ValueError("Could not read the selected Pages tree")


if __name__ == "__main__":
    if sys.argv[1:] == ["--extract"]:
        extract(os.environ["LEASE"], Path("artifacts/reused"))
    else:
        for key, value in outputs(os.environ["GITHUB_EVENT_NAME"], os.getenv("BASE"), os.environ["GITHUB_SHA"]).items():
            print(f"{key}={str(value).lower() if isinstance(value, bool) else value}")
