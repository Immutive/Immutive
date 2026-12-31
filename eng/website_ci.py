"""Build and check StructuralView for local review or project Pages. Never deploy."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import shutil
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
PORTAL = "https://immutive.github.io/Immutive/"
PROJECT_URL = PORTAL + "StructuralView/"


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
    coverage = site / "api-coverage.json"
    original = {path: revision(path) for path in (sample, coverage)}
    staged = sample.with_suffix(".tmp")
    with ZipFile(sample) as src, ZipFile(staged, "w") as dst:
        for entry in src.infolist():
            data = src.read(entry)
            if entry.filename in ("README.md", "README.ja.md"):
                data = rebase(data.decode("utf-8")).encode("utf-8")
            dst.writestr(entry, data)
    staged.replace(sample)
    coverage_text = rebase(coverage.read_text(encoding="utf-8"))
    coverage.write_text(coverage_text, encoding="utf-8")
    # Content changed after the product build, so its original cache keys are stale.
    downloads = {path: f"{path.name}?rev={revision(path)}" for path in (sample, coverage, source)}
    pattern = re.compile(re.escape(f"{REPO}/") + r"(?:tree|blob)/" +
                         re.escape(f"{commit}/{PRODUCT}") + r'/([^"#?<>\s]*)')
    targets = {unquote(name) for name in pattern.findall(coverage_text)}
    for path in site.rglob("index.html"):
        text = rebase(path.read_text(encoding="utf-8"))
        for file, digest in original.items():
            text = text.replace(f"{file.name}?rev={digest}", downloads[file])
        prefix = "../" * (len(path.relative_to(site).parts) - 1)
        for repository in (REPO, UPSTREAM):
            text = text.replace(f"{repository}/archive/{commit}.zip", prefix + downloads[source])
        targets.update(unquote(name) for name in pattern.findall(text))
        path.write_text(text, encoding="utf-8")
    for lang in ("", "ja"):
        home = (site / lang / "index.html").read_text(encoding="utf-8")
        for folder in ("", "StructuralView/", "Invariants/", "ValueCollections/", "Immutability/", "Purity/"):
            url = PORTAL + folder + ("ja/" if lang else "")
            if f'href="{url}"' not in home:
                raise ValueError(f"Missing project navigation to {url}")
        for file, route in ((sample, "guide"), (source, "guide"), (coverage, "api/coverage")):
            html = (site / lang / route / "index.html").read_text(encoding="utf-8")
            if downloads[file] not in html:
                raise ValueError(f"Missing current {file.name} download in {lang}/{route}")
    missing = {name for name in targets if name not in members and name + "/" not in members}
    if not targets or missing:
        raise ValueError(f"Check links against the source archive: {sorted(missing)[:10]}")
    print(f"Verified {len(targets)} source paths against {PRODUCT} at {commit}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_mutually_exclusive_group()
    parser.add_argument("--install-browser", action="store_true",
                        help="Prepare Chromium alongside the build or Core check and check both languages in parallel")
    modes.add_argument("--check-snapshot", type=Path, metavar="SITE",
                       help="Run standalone checks on the verified next directory without rebuilding it")
    modes.add_argument("--preview-archive", action="store_true",
                       help="Write a checked source archive for project assembly or a release snapshot")
    modes.add_argument("--project", action="store_true",
                        help="Stage the Immutive project site after separate product CI")
    parser.add_argument("--output", type=Path, help="New or empty folder for the assembled product")
    parser.add_argument("--archive", type=Path, help="Read-only snapshot of previously checked versions")
    args = parser.parse_args()
    if args.preview_archive and (not args.output or args.archive or args.output.exists() or args.output.is_symlink()):
        parser.error("--preview-archive needs a new --output and no previous --archive")
    full = not (args.project or args.preview_archive)
    if args.install_browser and not full:
        parser.error("--install-browser requires standalone checks")
    if args.check_snapshot and (args.archive or args.output):
        parser.error("--check-snapshot does not assemble a site")
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    output = ROOT / "artifacts"
    output.mkdir(exist_ok=True)
    destination = args.output.absolute() if args.output else output / "website"
    # Coverlet needs absolute paths for symbols.py to relativize to the product root.
    # The package CI keeps its normal source mapping and is independent of this docs job.
    env = dict(os.environ, DeterministicSourcePaths="false", PYTHONDONTWRITEBYTECODE="1")

    def run(*args):
        print("+", *args, flush=True)
        subprocess.run([sys.executable, *args], check=True, cwd=SV, env=env)

    def prepare(*command):
        # The release tests need Chromium, but the build and Core sample do not.
        with ThreadPoolExecutor(max_workers=1) as worker:
            prepared = worker.submit(run, *command)
            if args.install_browser:
                run("-m", "playwright", "install", "--with-deps", "--only-shell", "chromium")
            run("website/test_releases.py", "-v")
            run("-m", "unittest", "discover", "-s", "website/reference", "-v")
            prepared.result()

    def check_browsers(site):
        # Version fixtures mutate only a temporary copy. Each browser has its own loopback port.
        with ThreadPoolExecutor(max_workers=1) as worker:
            versions = worker.submit(run, "website/test_releases.py", "--site", site)
            run("website/browser_test.py", "--site", site, "--screenshots", output / "website-screens",
                *(["--parallel"] if args.install_browser else []))
            versions.result()

    if args.check_snapshot:
        # The calling workflow checks the catalog digest and the revision before invoking us.
        prepare("website/sample_build.py", "--verify-core")
        check_browsers(args.check_snapshot.absolute())
        return

    with TemporaryDirectory(dir=output) as directory:
        site = Path(directory) / "site"
        archive = Path(directory) / "archive"
        build = ["website/build.py", "--sha", commit, "--output", site]
        if not args.project:
            build.append("--parallel-preview")
        if full:
            # Run Core in the sample worker after the full ZIP to avoid competing .NET builds.
            prepare(*build, "--verify-core")
        else:
            run(*build)
        adapt(site, commit)
        run("website/check.py", "--site", site)
        if full:
            check_browsers(site)
        if args.archive:
            # Recover verifies each version and its digest before copying into the disposable stage.
            for version in json.loads((args.archive / "catalog.json").read_bytes()):
                run("website/releases.py", "recover", "--archive", archive,
                    "--source", args.archive.absolute(), "--version", version)
        run("website/releases.py", "put", "--archive", archive, "--site", site,
            "--version", "next", "--sha", commit)
        if args.preview_archive:
            # Reuse these exact bytes. Canonicals and redirects belong to releases.py assemble --url.
            shutil.copytree(archive, destination)
            return
        run("website/releases.py", "assemble", "--archive", archive, "--output", destination,
            *(["--url", PROJECT_URL] if args.project else []))


if __name__ == "__main__":
    main()
