"""Read-only release rehearsal for ValueCollections. No publication or tag operations."""
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import sys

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


def verify(baseline):
    if baseline.name != "Immutive.ValueCollections.1.0.0.nupkg" or sha256(baseline.read_bytes()).hexdigest() != BASELINE:
        raise ValueError("Invalid 1.0.0 baseline")
    reference = freshness()
    run("eng/validate.py", "--baseline", baseline)
    run("eng/check_aot.py", "artifacts", "--candidate-report", "artifacts/verification.json")
    run("eng/quality/probe.py")
    run("-m", "unittest", "discover", "-s", "eng/quality")
    evidence, probe, coverage = (json.loads((OUT / name).read_bytes()) for name in
                                 ("verification.json", "quality-probe.json", "coverage-summary.json"))
    package = OUT / f"{evidence['package']}.{evidence['version']}.nupkg"
    digest = sha256(package.read_bytes()).hexdigest()
    commit = git("rev-parse", "HEAD").decode().strip()
    if not (evidence["status"] == "passed" and coverage["status"] == "measured" and
            all(result["commit"] == commit for result in (evidence, probe, coverage)) and
            probe["package_sha256"] == evidence["package_sha256"] == digest and
            evidence["api_baseline"] == str(baseline)):
        raise ValueError("Unexpected candidate/measurement identity")
    record = dict(commit=commit, sha256=digest, baseline=BASELINE, publication=False,
                  candidate=evidence["version"], reference=reference, linux_x64_trim_aot="passed")
    (OUT / "parity.json").write_text(json.dumps(record, indent=2) + "\n")
    print("PASS ValueCollections Linux", record)


if __name__ == "__main__":
    verify(Path(sys.argv[1]).resolve())
