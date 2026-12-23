"""Save the verified, hosted project as the only commit on gh-pages."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory

from assemble import require
from production import verify

PAGES = "refs/heads/gh-pages"
MAIN = "refs/heads/main"


def save(root, commit, lease):
    metadata = verify(root, commit)
    require(not lease or (re.fullmatch(r"[0-9a-f]+", lease) and len(lease) == len(commit)
                          and lease.strip("0")), "Expected an exact gh-pages lease or empty for creation")
    with TemporaryDirectory() as temp:
        env = dict(os.environ, GIT_INDEX_FILE=str(Path(temp) / "index"))

        def git(*args, data=None):
            return subprocess.check_output(["git", "-c", "core.hooksPath=/dev/null",
                "-c", "user.name=github-actions[bot]", "-c", "user.email=41898282+github-actions[bot]@users.noreply.github.com",
                *args], input=data, env=env).decode().strip()

        require(git("rev-parse", "HEAD") == commit, "Expected the checked-out main commit")
        # Stage only verified bytes. Never use the checkout index, attributes or clean filters.
        entries = []
        for name in sorted(set(metadata["files"]) | {"portal.json"}):
            path = root / name
            require(path.is_file() and not path.is_symlink(), f"Unsafe file {name}")
            data = path.read_bytes()
            if name == "portal.json":
                require(json.loads(data) == metadata, "Manifest changed")
            else:
                require([len(data), sha256(data).hexdigest()] == metadata["files"][name], f"Changed file {name}")
            blob = git("hash-object", "-w", "--no-filters", "--stdin", data=data)
            entries.append(f"100644 {blob}\t{name}\0")
        git("update-index", "-z", "--index-info", data="".join(entries).encode())
        snapshot = git("commit-tree", git("write-tree"), "-m", "Immutive Pages " + commit)
        require(git("ls-remote", "--exit-code", "--refs", "origin", MAIN) == f"{commit}\t{MAIN}", "Stale main")
        git("push", "--no-follow-tags", f"--force-with-lease={PAGES}:{lease}", "origin", f"{snapshot}:{PAGES}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--lease", required=True)
    save(**vars(parser.parse_args()))
