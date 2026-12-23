"""Offline migration audit and current policy checks. No network or ref writes."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[1]
SOURCES = ("StructuralView", "ValueCollections")
QUALITY = {"report.py", "schema.json", "test_origin.py", "test_report.py"}


def check(condition, message):
    if not condition:
        raise ValueError(message)


def unique(fields):
    result = dict(fields)
    check(len(fields) == len(result), "Duplicate JSON key")
    return result


def read(path):
    check(path.is_file() and not path.is_symlink(), f"Expected regular file {path}")
    return path.read_bytes().replace(b"\r\n", b"\n")


def manifest():
    data = json.loads(read(ROOT / "eng/provenance.json"), object_pairs_hook=unique)
    check(data["schema"] == 1 and set(data["imports"]) == set(SOURCES), "Unexpected provenance schema")
    return data


def git(*args, root=ROOT):
    return subprocess.check_output(["git", "--no-replace-objects", *args], cwd=root).decode().rstrip("\n")


def tree(ref):
    entries = {}
    for entry in git("ls-tree", "-rz", ref).split("\0"):
        if entry:
            info, path = entry.split("\t", 1)
            entries[path] = info  # File mode, object type and full object ID.
    return entries


def subtree(entries, prefix):
    return {p[len(prefix):]: item for p, item in entries.items() if p.startswith(prefix)}


def compare(source, imported, pilot, baseline, allowed):
    changed = {p for p in source.keys() | imported.keys() if source.get(p) != imported.get(p)}
    check(sorted(changed) == sorted(allowed), f"Unexpected migration changes {sorted(changed)}")
    for path in allowed:
        check(path in source and path in imported and baseline.get(path) == source[path]
              and pilot.get(path) == imported[path], f"Unexpected pilot overlay {path}")
    return len(source) - len(changed)


def history(data, sources=None):
    check(git("rev-parse", "--is-shallow-repository") == "false", "History audit requires fetch-depth 0")
    migration, pilot, baseline = (data[k] for k in ("migration", "pilot", "baseline"))
    parents = [pilot] + [data["imports"][name]["head"] for name in SOURCES]
    for commit in [migration, baseline] + parents:
        check(re.fullmatch("[0-9a-f]{64}", commit), "Expected full migration commit")
    check(git("show", "--no-patch", "--format=%P", migration).split() == parents,
          "Migration must preserve all three parents in order")
    git("merge-base", "--is-ancestor", migration, "HEAD")
    git("merge-base", "--is-ancestor", baseline, pilot)
    moved, trial, original = (tree(c) for c in (migration, pilot, baseline))
    result = {}
    for name, count in zip(SOURCES, (4, 5)):
        item = data["imports"][name]
        prefix = f"products/{name}/"
        parent = item["head"]
        files = tree(parent)
        commits = set(git("rev-list", parent).splitlines())
        check(len(commits) == item["commits"] and len(files) == item["entries"], f"Incomplete {name}")
        matched = compare(files, subtree(moved, prefix), subtree(trial, prefix),
                          subtree(original, prefix), item["overlays"])
        tags = item["tags"]
        check(len(tags) == count and len({t["target"] for t in tags.values()}) == count,
              f"Unexpected historical tags for {name}")
        for tag, record in tags.items():
            check(re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+(?:-(?:alpha|rc)\.[0-9]+)?", tag)
                  and record["target"] in commits, f"Missing historical target {name}@{tag}")
            if sources:
                repo = sources / name
                ref = "refs/tags/" + tag
                check(git("rev-parse", ref, root=repo) == record.get("annotation", record["target"])
                      and git("rev-parse", ref + "^{commit}", root=repo) == record["target"],
                      f"Source tag mismatch {name}@{tag}")
        if sources:
            check(git("rev-parse", parent + "^{tree}", root=sources / name)
                  == git("rev-parse", parent + "^{tree}"), f"Source tree mismatch {name}")
        result[name] = dict(commits=len(commits), entries=len(files), unchanged=matched,
                            overlays=len(files) - matched, tagTargets=len(tags))
    prefixes = tuple(f"products/{name}/" for name in SOURCES)
    check(all(moved.get(p) == trial.get(p) for p in moved.keys() | trial.keys() if not p.startswith(prefixes)),
          "Migration changed files outside the imported products")
    return dict(commit=migration, parents=len(parents), imports=result, sourceRefsChecked=bool(sources))


def policy(data, root=ROOT):
    rule = data["policy"]
    quality = rule["quality"]
    check(type(rule["edition"]) is int and rule["edition"] > 0
          and re.fullmatch("[0-9a-f]{40}", rule["commit"]), "Invalid policy pin")
    check(set(quality) == {"commit", "files"} and set(quality["files"]) == QUALITY
          and re.fullmatch("[0-9a-f]{40}", quality["commit"]), "Invalid quality origin")
    document = read(root / "policy/development.md").decode()
    check(document.startswith("# Immutive 共通開発方針\n"), "Invalid development policy")
    edition = re.search(r"^第([1-9][0-9]*)版(?:\s|$)", document, re.M)
    check(edition and int(edition[1]) >= rule["edition"], "Invalid development policy edition")
    skill = ".agents/skills/immutive-development/SKILL.md"
    check(read(root / skill).startswith(b"---\nname: immutive-development\n"), "Missing common skill")
    link = "https://github.com/Immutive/Immutive/blob/main/"
    for product in [root, *(root / "products" / name for name in SOURCES)]:
        name = product.relative_to(root).as_posix()
        for rel in ("AGENTS.md", ".github/pull_request_template.md"):
            text = read(product / rel).decode()
            prefix = "" if product == root and rel == "AGENTS.md" else link
            expected = f"[Immutive 共通開発方針]({prefix}policy/development.md)"
            check(text.count(expected) == 1 and text.count("[Immutive 共通開発方針") == 1
                  and "Immutive/.github/blob/" not in text, f"Expected one policy link at {name}/{rel}")
            if rel == "AGENTS.md":
                check(text.count(f"[共通開発手順]({prefix}{skill})") == 1, f"Check skill link at {name}")
        if product != root:
            folder = product / "eng/quality"
            check(not folder.is_symlink(), f"Unexpected symlink at {folder}")
            for stale in [product / skill, *(folder / f for f in ("origin.json", "schema.json", "test_origin.py"))]:
                check(not stale.exists() and not stale.is_symlink(), f"Unexpected shared copy at {stale}")
            for file in ("report.py", "test_report.py"):
                check(b"assurance/v1" in read(folder / file), f"Expected v1 entry point at {name}/{file}")
    directory = root / "assurance/v1"
    check(not directory.is_symlink(), "Unexpected symlink for quality v1")
    origin = json.loads(read(directory / "origin.json"), object_pairs_hook=unique)
    check(origin == quality, "Different quality origin")
    for filename, digest in quality["files"].items():
        check(sha256(read(directory / filename)).hexdigest() == digest, f"Unexpected shared file {filename}")
    return dict(edition=int(edition[1]), policy="policy/development.md", skill=skill, quality=quality["commit"],
                references=(len(SOURCES) + 1) * 2, files=len(QUALITY))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--history", action="store_true", help="Check only the immutable migration snapshot")
    mode.add_argument("--policy", action="store_true", help="Check only the current working tree policy")
    parser.add_argument("--sources", type=Path, help="Also verify historical refs in sibling clones under DIR")
    args = parser.parse_args()
    if args.policy and args.sources:
        parser.error("--sources requires history verification")
    data = manifest()
    result = {}
    if not args.policy:
        result["history"] = history(data, args.sources)
    if not args.history:
        result["policy"] = policy(data)
    print(json.dumps(result, separators=(",", ":")))


if __name__ == "__main__":
    main()
