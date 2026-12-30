"""Keep the release evidence separate from the NuGet feed. Never install or execute uploaded content."""
from hashlib import sha256
import json
from pathlib import Path
import re
import subprocess

from . import report

HERE = Path(__file__).resolve().parent
PACKAGE = "Immutive.Invariants"
MARKER = "eng/quality/policy.json"
HISTORY = "eng/quality/history.json"
REPO = "https://github.com/Immutive/StructuralView"


def check_history(base):
    root = HERE.parents[1]
    old = None
    if base:
        if not re.fullmatch("[a-f0-9]{40}(?:[a-f0-9]{24})?", base):
            raise ValueError("Expected the complete PR base SHA")
        files = subprocess.check_output(["git", "ls-tree", "--name-only", base, "--", HISTORY],
                                        cwd=root, text=True).splitlines()
        if HISTORY in files:
            # Git revision paths need ./ to honor the same product root as ls-tree.
            content = subprocess.check_output(["git", "show", f"{base}:./{HISTORY}"], cwd=root)
            old = json.loads(content, object_pairs_hook=report.unique)
    report.check_history(report.read_json(root / HISTORY), PACKAGE, old)


def filename(version):
    return f"{PACKAGE}.{version}.quality.json"


def check_measurements(record, samples):
    from .invariants import MODELS, summarize
    from verify_matrix import TARGETS

    coverage = report.by_key(record["coverage"], "component")
    if (set(coverage) != {"runtime-" + t for t in TARGETS}
            or record["environment"]["target"] != ", ".join(TARGETS)
            or any(not row["lines"][0] for row in coverage.values())):
        raise ValueError("Expected runtime coverage for each target")
    metrics = report.by_key(record["metrics"], "name")
    if (metrics.get("generated_files") != dict(name="generated_files", unit="files", value=MODELS)
            or set(samples) != {"rebuild", "unchanged", "model", "unrelated"}):
        raise ValueError("Incomplete factory measurement")
    for kind, pairs in samples.items():
        prefix = "" if kind == "rebuild" else kind + "_"
        for key, value, unit in summarize(pairs):
            name = prefix + key
            if value <= 0 or metrics.get(name) != dict(name=name, value=value, unit=unit):
                raise ValueError("Missing or inconsistent build measurement: " + name)


def write_record(out, version, run, samples):
    site = out / "site"
    path = out / filename(version)
    data = dict(run=run, samples_ms=samples, report=report.read_json(site / "quality.json"),
                comparison=report.read_json(site / "comparison.json"),
                reproduce=(site / "reproduce.md").read_text(encoding="utf-8"))
    check_measurements(data["report"], samples)
    path.write_bytes(report.encode(data).encode())
    return path


def separate(release, version, download, *, tag=None):
    """Require exactly one named quality file and keep the existing package-only checks strict."""
    name = filename(version)
    matches = [a for a in release["assets"] if a.get("name") == name]
    tag = tag or "v" + version
    url = f"{REPO}/releases/download/{tag}/{name}"
    if (len(matches) != 1 or matches[0].get("state") != "uploaded"
            or matches[0].get("browser_download_url") not in (url, url.replace(tag, tag.replace("/", "%2F")))):
        raise ValueError("Missing or invalid Invariants quality asset")
    data = download(matches[0]["browser_download_url"])
    digest = sha256(data).hexdigest()
    notes = re.findall(r"^\*\*Invariants quality SHA-256\*\*\s+`([0-9a-f]{64})`\s*$",
                       release["body"] or "", re.M)
    if matches[0].get("digest") != "sha256:" + digest or notes != [digest]:
        raise ValueError("Invariants quality digest")
    return dict(release, assets=[a for a in release["assets"] if a.get("name") != name]), data


def replay(out, package, version, commit, raw, policy, history):
    """Reconstruct both the result and reproduction guide from the package and reviewed tag inputs."""
    data = json.loads(raw, object_pairs_hook=report.unique)
    report.check_run(data["run"], PACKAGE)
    expected = (PACKAGE, version, commit)
    out.mkdir(exist_ok=True, parents=True)
    source = out / "input.json"
    source.write_bytes(report.encode({key: value for key, value in data["report"].items()
                                     if key not in {"stage", "package_bytes"}}).encode())
    report.run("build", source, package, out, expected)
    report.bundle(source, package, out, expected, policy, history, data["run"])
    if write_record(out, version, data["run"], data["samples_ms"]).read_bytes() != raw:
        raise ValueError("Release measurements, comparison or instructions do not match")


def from_tag(root, out, pkg_bytes, version, commit, raw):
    # Only immutable, reviewed JSON from the tag, never Python from a release asset.
    out.mkdir(exist_ok=True, parents=True)
    inputs = []
    for name in (MARKER, HISTORY):
        path = out / Path(name).name
        path.write_bytes(subprocess.check_output(["git", "show", f"{commit}:./{name}"], cwd=root))
        inputs.append(path)
    package = out / f"{PACKAGE}.{version}.nupkg"
    package.write_bytes(pkg_bytes)
    replay(out, package, version, commit, raw, *inputs)


def install_site(bundle, stage, version, sha, packages):
    """Install the trusted generator's output, never a downloaded HTML asset."""
    import shutil

    record = report.read_json(bundle / "quality.json")
    expected = record["version"]
    valid = (expected.endswith("-qa.g" + sha[:12]) if version == "next" else expected == version)
    if PACKAGE not in packages or record["package"] != PACKAGE or record["commit"] != sha or not valid:
        raise ValueError("Invariants report does not match the website")
    output = stage / "quality/invariants"
    output.mkdir(parents=True)
    # Keep the standalone report distinct from the bilingual documentation routes.
    for name in ("index.html", "quality.md", "quality.json", "source.json", "policy.json",
                 "baseline.json", "comparison.md", "comparison.json", "history.json", "reproduce.md"):
        shutil.copyfile(bundle / name, output / ("report.html" if name == "index.html" else name))
