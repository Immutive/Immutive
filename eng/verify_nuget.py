"""Read-only checks for the release selected for NuGet.org and its repository-signed copy."""
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
from urllib.request import urlopen
from xml.etree import ElementTree as ET
from zipfile import BadZipFile, ZipFile

from verify_distribution import NAME, REPOSITORY, verify_terms
from verify_usage import GUIDE, NUGET_ORG, QUICK, SKILL, sdks, try_guide

GITHUB_API = "https://api.github.com/repos/Immutive/StructuralView"
NUGET = "https://api.nuget.org"
SIGNATURE = ".signature.p7s"


def download(url):
    with urlopen(url, timeout=45) as response:
        return response.read()


def check_metadata(release, version, commit, digest):
    tag = "v" + version
    name = f"{NAME}.{version}.nupkg"
    url = f"{REPOSITORY}/releases/download/{tag}/{name}"
    if (release.get("tag_name") != tag or release.get("target_commitish") != commit
            or release.get("draft") is not False or release.get("prerelease") is not False
            or not release.get("published_at") or release.get("html_url") != f"{REPOSITORY}/releases/tag/{tag}"):
        raise ValueError("GitHub の公開状態、タグまたは対象コミットが一致しません。")
    notes = re.findall(r"^\*\*SHA-256\*\*\s+`([0-9a-f]{64})`\s*$",
                       release.get("body") or "", re.MULTILINE)
    assets = release.get("assets", [])
    if notes != [digest] or len(assets) != 1:
        raise ValueError("リリースノートの SHA-256 または添付数が一致しません。")
    asset = assets[0]
    if (asset.get("name") != name or asset.get("browser_download_url") != url
            or asset.get("state") != "uploaded" or asset.get("digest") != f"sha256:{digest}"):
        raise ValueError("添付ファイルの名前、URL、状態または SHA-256 が一致しません。")
    return url


def contents(archive, *, signed):
    paths = archive.namelist()
    if len(set(p.casefold() for p in paths)) != len(paths) or (SIGNATURE in paths) != signed:
        raise ValueError("重複したファイルまたは想定と異なる署名の有無を検出しました。")
    return {path: sha256(archive.read(path)).digest() for path in paths if path != SIGNATURE}


def check_package(data, version, commit, digest):
    if sha256(data).hexdigest() != digest:
        raise ValueError("ダウンロードしたファイルの SHA-256 が一致しません。")
    with ZipFile(BytesIO(data)) as archive:
        metadata = ET.fromstring(archive.read(NAME + ".nuspec"))
        verify_terms(metadata)
        repo = metadata.find(".//{*}repository")
        if (metadata.findtext(".//{*}id") != NAME or metadata.findtext(".//{*}version") != version
                or repo is None or repo.get("url") != REPOSITORY or repo.get("commit") != commit
                or metadata.findall(".//{*}dependency")):
            raise ValueError("パッケージ ID、版、依存関係またはソースが一致しません。")
        return contents(archive, signed=False)


def verify_signature(package):
    # Only accept a signing certificate published by NuGet.org. Require the SDK to verify the signature.
    policy = json.loads(download(NUGET + "/v3-index/repository-signatures/5.0.0/index.json"))
    certificates = [item["fingerprints"]["2.16.840.1.101.3.4.2.1"] for item in policy["signingCertificates"]]
    if not certificates or not all(re.fullmatch(r"[a-fA-F0-9]{64}", value) for value in certificates):
        raise ValueError("NuGet.org のリポジトリ署名証明書を確認できません。")
    args = [arg for value in certificates for arg in ("--certificate-fingerprint", value)]
    try:
        report = subprocess.run(["dotnet", "nuget", "verify", package, "--all", *args,
                                 "--force-english-output", "--verbosity", "detailed"],
                                stdout=subprocess.PIPE, text=True, check=True).stdout
    except subprocess.CalledProcessError as error:
        print(error.stdout or "", flush=True)
        raise
    # The signed owner is the publishing account. The nuspec authors field is supplied by the build.
    fields = ("Signature type:", "Service index:", "Owners:")
    if [line for line in report.splitlines() if line.startswith(fields)] != [
            "Signature type: Repository", f"Service index: {NUGET_ORG}", "Owners: Immutive"]:
        raise ValueError("NuGet.org のリポジトリ署名と所有者 Immutive を確認できません。")
    print("NuGet.org のリポジトリ署名と公開時の所有者 Immutive を確認しました。", flush=True)


def check_published(root, version, expected):
    with TemporaryDirectory() as folder:
        package = Path(folder) / f"{NAME}.{version}.nupkg"
        url = f"{NUGET}/v3-flatcontainer/{NAME.lower()}/{version}/{package.name.lower()}"
        package.write_bytes(download(url))
        verify_signature(package)
        with ZipFile(package) as archive:
            if contents(archive, signed=True) != expected:
                raise ValueError("署名以外に GitHub と NuGet.org の配布内容が異なる箇所があります。")
        # The quick start follows the release. The longer examples can already target the next build.
        current = ET.parse(root / "Directory.Build.props").findtext("PropertyGroup/Version")
        guides = (QUICK, GUIDE, SKILL) if current == version else (QUICK,)
        for sdk in sdks():
            for guide in guides:
                try_guide(package, root, version, sdk, guide, online=True)


def check_nuget(root, version, digest, published):
    if not re.fullmatch(r"(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}", version):
        raise ValueError("正式版の版番号を指定してください。")
    if not re.fullmatch(r"[a-fA-F0-9]{64}", digest):
        raise ValueError("配布時の SHA-256 を指定してください。")
    digest = digest.lower()
    commit = subprocess.check_output(
        ["git", "rev-parse", "--verify", f"refs/tags/v{version}^{{commit}}"], cwd=root, text=True).strip()
    subprocess.run(["git", "merge-base", "--is-ancestor", commit, "HEAD"], cwd=root, check=True)
    release = json.loads(download(f"{GITHUB_API}/releases/tags/v{version}"))
    url = check_metadata(release, version, commit, digest)
    try:
        expected = check_package(download(url), version, commit, digest)
        print(f"{NAME} {version}  Git {commit}  SHA-256 {digest}", flush=True)
        if published:
            check_published(root, version, expected)
    except (BadZipFile, KeyError, ET.ParseError) as error:
        raise ValueError(f"配布物または署名情報が不正です。{error}") from error
