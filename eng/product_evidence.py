"""Record the Linux release checks for each original StructuralView package.

The caller runs the tagged checks before write_all. Replay reads bytes only.
"""
from hashlib import sha256
from io import BytesIO
import json
import re
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from package_set import DEPENDENCIES, INVARIANTS, NAME, check_member, release_digest, runtime_path
from verify_distribution import REPOSITORY
from verify_matrix import TARGETS

SCOPE = {
    NAME: "Generated schema consumer and Core Native AOT / 生成スキーマ・Core Native AOT",
    NAME + ".Validation": "ValidationContracts / モデルの検証と規則",
    NAME + ".Editing": "EditingContracts with a separate model / 外部モデルの編集契約",
    NAME + ".Blazor": "Razor rendering and static assets / Razor 描画・静的ファイル",
    NAME + ".WinForms": "Windows Forms consumer cross-build / Windows Forms 利用側のクロスビルド",
    NAME + ".Wpf": "WPF consumer cross-build / WPF 利用側のクロスビルド",
}
VERSION = r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}"


def filename(name, version):
    if name not in SCOPE or not re.fullmatch(VERSION, version):
        raise ValueError("Expected a StructuralView package and a stable version")
    return f"{name}.{version}.quality.json"


def evidence(name, version, commit, data, minimum, run_id, attempt):
    filename(name, version)
    if (not re.fullmatch(VERSION, minimum)
            or not re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", commit)
            or not all(isinstance(n, str) and re.fullmatch("[1-9][0-9]*", n) for n in (run_id, attempt))):
        raise ValueError("Invalid release inputs")
    with ZipFile(BytesIO(data)) as archive:
        paths = [p.casefold() for p in archive.namelist()]
        if (len(set(paths)) != len(paths) or ".signature.p7s" in paths
                or [p for p in paths if p.endswith(".nuspec")] != [name.lower() + ".nuspec"]):
            raise ValueError("Expected one unsigned package without ambiguous entries")
        check_member(archive, name, version, commit, invariants_minimum=minimum)
        spec = ET.fromstring(archive.read(name + ".nuspec"))
        deps = {d.attrib["id"]: d.attrib["version"] for d in spec.findall(".//{*}dependency")}
        dll = runtime_path(name) + ".dll"
        dll_bytes = archive.getinfo(dll).file_size
        tools = {n: archive.getinfo(n).file_size for n in archive.namelist()
                 if n.startswith("analyzers/") and n.endswith(".dll")}
    record = dict(
        schema=1, stage="release-packaging", tag=f"structuralview/v{version}",
        package=name, version=version, commit=commit, package_sha256=sha256(data).hexdigest(),
        package_bytes=len(data), runtime=dll, runtime_bytes=dll_bytes, analyzer_bytes=tools,
        direct_dependencies=deps, suite_invariants_minimum=minimum,
        run=f"{REPOSITORY}/actions/runs/{run_id}/attempts/{attempt}",
        environment="Linux x64", consumer_targets=[
            t + ("-windows" if name.endswith((".WinForms", ".Wpf")) else "") for t in TARGETS],
        checks=["Package metadata and Source Link", SCOPE[name]],
        result="Release packaging checks passed / 配布準備の検査に合格",
        limitations=("No Windows execution, coverage, performance thresholds or feed verification in this record. "
                     "この記録では Windows での実行、カバレッジ、性能上限、配布元は未確認です。"),
        reproduce=("Compare the original unsigned file with the digest and review the linked run. "
                   "署名前の原本の SHA-256 とリンク先の検査結果を確認してください。"))
    return (json.dumps(record, ensure_ascii=False, sort_keys=True, indent=2) + "\n").encode()


def _run(proof):
    url = json.loads(proof).get("run")
    prefix = REPOSITORY + "/actions/runs/"
    match = re.fullmatch(re.escape(prefix) + r"([1-9][0-9]*)/attempts/([1-9][0-9]*)", url or "")
    if not match:
        raise ValueError("Invalid packaging run")
    return match.groups()


def verify(name, version, commit, data, minimum, proof):
    if proof != evidence(name, version, commit, data, minimum, *_run(proof)):
        raise ValueError("Release evidence does not match the verified package and inputs")


def _names():
    names = [n for n in DEPENDENCIES if n != INVARIANTS]
    if set(names) != set(SCOPE):
        raise ValueError("Review release evidence scope when changing the product")
    return names


def write_all(feed, version, commit, minimum, run_id, attempt):
    records = {}
    for name in _names():
        file = filename(name, version)
        package = feed / f"{name}.{version}.nupkg"
        if package.is_symlink() or not package.is_file() or (feed / file).exists():
            raise ValueError("Missing original package or evidence already present")
        records[file] = evidence(name, version, commit, package.read_bytes(), minimum, run_id, attempt)
    for file, proof in records.items():
        with (feed / file).open("xb") as output:
            output.write(proof)
    return release_digest({key: sha256(value).hexdigest() for key, value in records.items()})


def separate(release, version, download):
    """Check each release asset and the checksum list before returning package-only metadata."""
    tag = "structuralview/v" + version
    if release.get("tag_name") != tag:
        raise ValueError("Wrong StructuralView release tag")
    assets = release["assets"]
    proofs, hashes = {}, {}
    for name in _names():
        file = filename(name, version)
        matches = [a for a in assets if a.get("name") == file]
        urls = {f"{REPOSITORY}/releases/download/{part}/{file}"
                for part in (tag, tag.replace("/", "%2F"))}
        if (len(matches) != 1 or matches[0].get("state") != "uploaded"
                or matches[0].get("browser_download_url") not in urls):
            raise ValueError("Missing or invalid quality attachment: " + file)
        proof = download(matches[0]["browser_download_url"])
        digest = sha256(proof).hexdigest()
        if matches[0].get("digest") != "sha256:" + digest:
            raise ValueError("Wrong quality attachment digest")
        proofs[name], hashes[file] = proof, digest
    notes = re.findall(r"^\*\*StructuralView quality SHA-256\*\*[ \t]+`([0-9a-f]{64})`[ \t]*\r?$",
                       release.get("body") or "", re.M)
    if notes != [release_digest(hashes)] or len({_run(raw) for raw in proofs.values()}) != 1:
        raise ValueError("Release evidence digest or workflow attempt mismatch")
    return dict(release, assets=[a for a in assets if a.get("name") not in hashes]), proofs
