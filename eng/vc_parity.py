"""Read-only release rehearsal for ValueCollections. No publication or tag operations."""
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
PRODUCT = "products/ValueCollections"
VC = ROOT / PRODUCT
ENG = VC / "eng"
OUT = VC / "artifacts"
TARGETS = "2ee27c82e4e2d6f5780e5aaf4b18df29630a7b0ced6a51111b52d712312529d1"
BASELINE = "345d801cd019ea0f0f3cfb39027eeb8f89fc8e66adac62e1281032a54bcf62e7"
PREFIX = "https://raw.githubusercontent.com/Immutive/"
REPO = "https://github.com/Immutive/Immutive"


def replace_once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Review migrated validator context: {old}")
    return text.replace(old, new)


def prepare(work):
    # Retain the original checks and lib project URL. Only the source repo and file
    # locations change. The old signature check runs against the unmodified scripts.
    checker = work / "check_debug_symbols.cs"
    adjust = lambda s: replace_once(s, PREFIX + "ValueCollections/", PREFIX + "Immutive/")
    checker.write_text(adjust((ENG / checker.name).read_text()), encoding="utf-8")
    text = adjust((ENG / "validate.py").read_text())
    edits = [
        ("ROOT = Path(__file__).resolve().parents[1]", f"ROOT = Path({str(VC)!r})"),
        ('repository.get("url") == REPOSITORY_URL', f'repository.get("url") == "{REPO}"'),
        ('checker = ROOT / "eng/check_debug_symbols.cs"', f"checker = Path({str(checker)!r})"),
        ('"-o", str(ARTIFACTS), "-warnaserror"', f'"-o", str(ARTIFACTS), "-warnaserror", "-p:RepositoryUrl={REPO}"'),
    ]
    for old, new in edits:
        text = replace_once(text, old, new)
    (work / "validate.py").write_text(text, encoding="utf-8")
    # Locate the adjusted validator first when measuring the exact candidate.
    probe = replace_once((ENG / "quality/probe.py").read_text(),
                         "sys.path.insert(0, str(Path(__file__).resolve().parents[1]))",
                         f"sys.path.insert(0, {str(work)!r})")
    (work / "probe.py").write_text(probe, encoding="utf-8")


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def freshness():
    sys.path.insert(0, str(ENG))
    import check_publication_evidence as publication
    publication.check()
    ref = json.loads(publication.MANIFEST.read_bytes())["input_reference"]
    # Git tree paths before the import were relative to the old repository root.
    changed = git("diff", "--name-only", "-z", ref + "^{tree}", "HEAD:" + PRODUCT,
                  "--", *publication.INPUT_PATHS).decode().strip("\0").split("\0")
    for path in filter(None, changed):
        if path == "Directory.Build.targets" and git("rev-parse", "HEAD:" + PRODUCT + "/" + path).decode().strip() == TARGETS:
            continue  # Audited monorepo Source Link mapping only.
        if path == "Directory.Build.props" and publication.normalize_props(git("show", ref + ":" + path)) == \
                publication.normalize_props(git("show", "HEAD:" + PRODUCT + "/" + path)):
            continue
        raise ValueError("Publication evidence needs new measurements: " + path)
    return ref


def run(*args, cwd=VC, env=None):
    subprocess.run([sys.executable, *args], cwd=cwd, env=env, check=True)


def verify(baseline):
    if baseline.name != "Immutive.ValueCollections.1.0.0.nupkg" or sha256(baseline.read_bytes()).hexdigest() != BASELINE:
        raise ValueError("Invalid 1.0.0 baseline")
    reference = freshness()
    with TemporaryDirectory() as folder:
        work = Path(folder)
        prepare(work)
        env = dict(os.environ, PYTHONPATH=str(ENG), PYTHONDONTWRITEBYTECODE="1")
        run(work / "validate.py", "--baseline", baseline, env=env)
        run("eng/check_aot.py", "artifacts", "--candidate-report", "artifacts/verification.json")
        run(work / "probe.py", env=env)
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
