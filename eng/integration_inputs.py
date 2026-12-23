"""Determine integration requirements without GitHub's path-list truncation."""
import os
import re
import subprocess

DOCS = {"README.md", "README.ja.md", "AGENTS.md", ".github/pull_request_template.md"}


def required(pairs):
    if not pairs or len(pairs) % 2:
        return True
    for status, path in zip(pairs[::2], pairs[1::2]):
        if status not in ("A", "M"):
            return True
        if path in DOCS or re.fullmatch(r"docs/[a-zA-Z0-9_-]+(?:\.ja)?\.md", path):
            continue
        return True
    return False


def changed(base, head):
    if not all(s and re.fullmatch(r"[a-f0-9]{40}(?:[a-f0-9]{24})?", s) and s.strip("0") for s in (base, head)):
        return True
    result = subprocess.run(["git", "diff", "--no-ext-diff", "--no-renames", "--name-status",
                             "-z", base, head, "--"], stdout=subprocess.PIPE)
    return result.returncode != 0 or required([os.fsdecode(x) for x in result.stdout.split(b"\0")[:-1]])


if __name__ == "__main__":
    print("rebuild=" + str(changed(os.getenv("BASE"), os.getenv("GITHUB_SHA"))).lower())
