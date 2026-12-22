"""Build the StructuralView v1 preview from this checkout without publishing anything."""
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from urllib.parse import unquote
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
PRODUCT = "products/StructuralView"
SV = ROOT / PRODUCT
UPSTREAM = "https://github.com/Immutive/StructuralView"
REPO = "https://github.com/Immutive/Immutive"


def adapt(site, commit):
    """Only rebase generated links for this revision. Historical tags and issues stay upstream."""
    info = json.loads((site / "site.json").read_bytes())
    if info["version"] != "next" or info["sha"] != commit:
        raise ValueError("Only the current development build may be adapted")
    # A GitHub archive of the entire monorepo would break the guide's root-relative commands.
    source = site / "source.zip"
    subprocess.run(["git", "archive", "--format=zip", "--output", source, f"{commit}:{PRODUCT}"],
                   cwd=ROOT, check=True)
    # Keep the independent product layout and include its design inputs at this exact revision.
    design = site / "design.zip"
    subprocess.run(["git", "archive", "--format=zip", "--output", design, commit, "design"],
                   cwd=ROOT, check=True)
    with ZipFile(design) as shared, ZipFile(source, "a") as target:
        for entry in shared.infolist():
            target.writestr(entry, shared.read(entry))
    design.unlink()
    with ZipFile(source) as archive:
        members = set(archive.namelist())
        if not {"LICENSE", "global.json", "StructuralView.slnx", "design/brand.py", "design/components.css"} <= members or archive.testzip():
            raise ValueError("Incomplete source download")

    def rebase(text):
        for kind in ("tree", "blob"):
            text = text.replace(f"{UPSTREAM}/{kind}/{commit}", f"{REPO}/{kind}/{commit}/{PRODUCT}")
        return text.replace(f'href="{UPSTREAM}"', f'href="{REPO}/tree/{commit}/{PRODUCT}"')

    def revision(path):
        return sha256(path.read_bytes()).hexdigest()[:16]

    sample = site / "sample.zip"
    original = revision(sample)
    staged = sample.with_suffix(".tmp")
    with ZipFile(sample) as src, ZipFile(staged, "w") as dst:
        for entry in src.infolist():
            data = src.read(entry)
            if entry.filename == "README.md":
                data = rebase(data.decode("utf-8")).encode("utf-8")
            dst.writestr(entry, data)
    staged.replace(sample)
    changed = revision(sample)
    pattern = re.compile(re.escape(f"{REPO}/") + r"(?:tree|blob)/" +
                         re.escape(f"{commit}/{PRODUCT}") + r'/([^"#?<>\s]*)')
    targets = set()
    for path in [site / "api-coverage.json", *site.rglob("index.html")]:
        text = rebase(path.read_text(encoding="utf-8"))
        text = text.replace("sample.zip?rev=" + original, "sample.zip?rev=" + changed)
        prefix = "../" * (len(path.relative_to(site).parts) - 1)
        text = text.replace(f"{UPSTREAM}/archive/{commit}.zip", prefix + "source.zip")
        targets.update(unquote(name) for name in pattern.findall(text))
        path.write_text(text, encoding="utf-8")
    missing = {name for name in targets if name not in members and name + "/" not in members}
    if not targets or missing:
        raise ValueError(f"Check links against the source archive: {sorted(missing)[:10]}")
    print(f"Verified {len(targets)} source paths against {PRODUCT} at {commit}", flush=True)


def main():
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    output = ROOT / "artifacts"
    output.mkdir(exist_ok=True)
    # Coverlet needs absolute paths for symbols.py to relativize to the product root.
    # The package CI keeps its normal source mapping and is independent of this docs job.
    env = dict(os.environ, DeterministicSourcePaths="false", PYTHONDONTWRITEBYTECODE="1")

    def run(*args):
        print("+", *args, flush=True)
        subprocess.run([sys.executable, *args], check=True, cwd=SV, env=env)

    with TemporaryDirectory(dir=output) as directory:
        site = Path(directory) / "site"
        archive = Path(directory) / "archive"
        # Keep the upstream website suite, adapting the downloads before site and browser checks.
        run("website/test_releases.py", "-v")
        run("-m", "unittest", "discover", "-s", "website/reference", "-v")
        run("website/sample_build.py", "--verify-core")
        run("website/build.py", "--sha", commit, "--output", site)
        adapt(site, commit)
        run("website/check.py", "--site", site)
        run("website/browser_test.py", "--site", site, "--screenshots", output / "website-screens")
        run("website/test_releases.py", "--site", site)
        run("website/releases.py", "put", "--archive", archive, "--site", site,
            "--version", "next", "--sha", commit)
        run("website/releases.py", "assemble", "--archive", archive, "--output", output / "website")


if __name__ == "__main__":
    main()
