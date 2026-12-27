"""Validate ValueCollections locally or from the release job. No publication or tag operations."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import sys
from xml.etree import ElementTree as ET

if __package__:
    from . import release_route
else:
    import release_route

ROOT = Path(__file__).resolve().parents[1]
PRODUCT = "products/ValueCollections"
VC = ROOT / PRODUCT
OUT = VC / "artifacts"
BASELINE = "345d801cd019ea0f0f3cfb39027eeb8f89fc8e66adac62e1281032a54bcf62e7"
REPO = "https://github.com/Immutive/Immutive"


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def freshness():
    run("eng/check_publication_evidence.py", "--release")
    return json.loads((VC / "docs/publication-evidence.json").read_bytes())["input_reference"]


def run(*args):
    subprocess.run([sys.executable, *args], cwd=VC, env=dict(os.environ, PYTHONDONTWRITEBYTECODE="1"), check=True)


def verify(baseline, release=None):
    # Evidence is collected even on failure. A retry must not retain an earlier pass.
    result = OUT / "parity.json"
    result.unlink(missing_ok=True)
    if baseline.name != "Immutive.ValueCollections.1.0.0.nupkg" or sha256(baseline.read_bytes()).hexdigest() != BASELINE:
        raise ValueError("Invalid 1.0.0 baseline")
    commit = git("rev-parse", "HEAD").decode().strip()
    route = release_route.route
    args = []
    if release is not None:
        folder, expected = release
        manifest = json.loads((folder / "release.json").read_bytes(), object_pairs_hook=route.unique)
        release_route.verify(folder, expected, route.VC, manifest["version"], "github-release", commit, [])
        filename, = manifest["sha256"]
        args = ["--release-package", folder / "packages" / filename]
    reference = freshness()
    run("eng/validate.py", "--baseline", baseline, *args)
    run("eng/check_aot.py", "artifacts", "--candidate-report", "artifacts/verification.json")
    run("eng/quality/probe.py")
    run("-m", "unittest", "discover", "-s", "eng/quality")
    evidence, probe, coverage = (json.loads((OUT / name).read_bytes(), object_pairs_hook=route.unique) for name in
                                 ("verification.json", "quality-probe.json", "coverage-summary.json"))
    version = (manifest["version"] if release is not None else
               ET.parse(VC / "Directory.Build.props").findtext("PropertyGroup/Version"))
    identity = dict(package=route.COLL, version=version, commit=commit)
    if not (version and evidence.get("mode") == "full" and evidence.get("status") == "passed" and
            all(row.get(k) == v for row in (evidence, probe) for k, v in identity.items())):
        raise ValueError("Unexpected candidate/measurement identity or verification mode")
    package = OUT / f"{route.COLL}.{version}.nupkg"
    digest = sha256(package.read_bytes()).hexdigest()
    if not (coverage["status"] == "measured" and coverage["commit"] == commit and
            probe.get("package_sha256") == evidence.get("package_sha256") == digest and
            (release is None or manifest["sha256"] == {package.name: digest}) and
            evidence["api_baseline"] == str(baseline)):
        raise ValueError("Unexpected candidate/measurement identity")
    record = dict(commit=commit, sha256=digest, baseline=BASELINE, publication=False,
                  candidate=version, reference=reference, linux_x64_trim_aot="passed")
    result.write_text(json.dumps(record, indent=2) + "\n")
    print("PASS ValueCollections Linux", record)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("--release", nargs=2, metavar=("DIRECTORY", "MANIFEST_SHA256"))
    args = parser.parse_args()
    verify(args.baseline.resolve(), (Path(args.release[0]).absolute(), args.release[1]) if args.release else None)
