"""Check the current shared policy and quality implementation. No network or ref writes."""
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


def policy(data, root=ROOT):
    rule = data["policy"]
    quality = rule["quality"]
    check(type(rule["edition"]) is int and rule["edition"] > 0
          and re.fullmatch("[0-9a-f]{40}", rule["commit"]), "Invalid policy pin")
    check(set(quality) == {"commit", "files"} and set(quality["files"]) == QUALITY
          and re.fullmatch("[0-9a-f]{40}", quality["commit"]), "Invalid quality origin")
    check(read(root / "docs/quality.md").strip(), "Empty docs/quality.md")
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


if __name__ == "__main__":
    print(json.dumps(policy(manifest()), separators=(",", ":")))
