"""Build missing public versions from their own commits. Never run a release with deployment rights."""
from contextlib import contextmanager
from pathlib import Path
import json
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

from assemble import ROOT, SV, PRODUCTS, inventory, read, require
from releases_index import catalog

RELEASES = ROOT / "products/StructuralView/website/releases.py"


@contextmanager
def checkout(commit):
    with TemporaryDirectory() as temp:
        path = Path(temp) / "source"
        subprocess.run(["git", "worktree", "add", "-q", "--detach", path, commit], cwd=ROOT, check=True)
        try:
            yield path
        finally:
            subprocess.run(["git", "worktree", "remove", "--force", path], cwd=ROOT, check=True)


def generate(target, name, version, commit):
    # Build the tag's examples, API and downloads, including its own design and product sources.
    with checkout(commit) as source:
        if name == SV:
            snapshot = source / "artifacts/snapshot"
            subprocess.run([sys.executable, "eng/website_ci.py", "--preview-archive", "--output", snapshot],
                           cwd=source, check=True)
            subprocess.run([sys.executable, RELEASES, "snapshot", "--source", snapshot, "--archive", target,
                            "--version", version, "--sha", commit], cwd=ROOT, check=True)
        elif name == "Purity" and version == "1.0.0":
            # The first release predates its site. Read the three paired documents from the tag.
            import purity
            purity.render(target, version, commit, source / "products/Purity")
        else:
            subprocess.run([sys.executable, "-B", "-c",
                            "from pathlib import Path; import sys, views; "
                            "views.render_product(Path(sys.argv[1]), *sys.argv[2:])",
                            target, name, version, commit], cwd=source / "portal", check=True)


def stage(site, snapshot, cache, releases, published=None):
    """Only copy entries named by the fresh Release index, never the cache as a whole."""
    require(set(releases) == set(PRODUCTS), "Incomplete Release index")
    if snapshot is None:
        require(published and (site / SV / "next/site.json").is_file(), "Missing StructuralView")
    else:
        require(set(read(snapshot / "catalog.json")) == {"next"}, "Expected only the development snapshot")
    cache.mkdir(parents=True, exist_ok=True)
    inventory(cache)
    for name, versions in releases.items():
        retained = set(catalog(versions)["versions"])
        for version, commit in versions.items():
            require(re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", commit), "Invalid release commit")
            if version not in retained:
                continue
            if name == SV and snapshot is None:
                continue  # assemble.reuse checked and copied this entire product.
            path = Path(name) / "v" / version
            if name != SV and published and (published / path).is_dir():
                require(read(published / path / "site.json")["sha"] == commit, "Released SHA changed")
                shutil.copytree(published / path, site / path)
                continue
            entry = cache.resolve() / name / version / commit
            if not entry.exists():
                entry.parent.mkdir(exist_ok=True, parents=True)
                with TemporaryDirectory(dir=entry.parent) as temp:
                    output = Path(temp) / "build"
                    output.mkdir()
                    generate(output, name, version, commit)
                    (output / "inventory.json").write_text(json.dumps(inventory(output)), encoding="utf-8")
                    output.rename(entry)
            hashes = inventory(entry)
            hashes.pop("inventory.json")
            require(hashes == read(entry / "inventory.json"), f"Cache mismatch for {name} {version}")
            if name == SV:
                subprocess.run([sys.executable, RELEASES, "recover", "--source", entry,
                                "--archive", snapshot, "--version", version], cwd=ROOT, check=True)
            else:
                shutil.copytree(entry / path, site / path)
                (site / path / "site.json").write_text(json.dumps(dict(version=version, sha=commit)))
