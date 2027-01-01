"""配布する ZIP の内容と、ビルド元のコミットを突き合わせる。"""
from pathlib import Path
import re
import subprocess
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from verify_source_link import PRODUCT, is_monorepo, verify_source_link

REPOSITORY = "https://github.com/Immutive/Immutive"
# Only a separately checked-out historical release uses the original source identity.
LEGACY_REPOSITORY = "https://github.com/Immutive/StructuralView"
NAME = "Immutive.StructuralView"
COPYRIGHT = "Copyright (c) 2026 Immutive"


def repository_for(source):
    return REPOSITORY if is_monorepo(source) else LEGACY_REPOSITORY


def readme_base(commit):
    return f"{REPOSITORY}/blob/{commit}/{PRODUCT}"


def verify_skills(archive, source, name, version, commit):
    if name == NAME:
        folder = source
        slug = "structuralview"
        files = ("SKILL.md", "SKILL.ja.md")
    else:
        project = name.removeprefix("Immutive.") if name.startswith(NAME + ".") else name
        folder = source / "src" / project
        slug = name.lower().replace(".", "-")
        files = ("SKILL.md",)
    expected = [f"skills/{slug}/{file}" for file in files]
    if sorted(p for p in archive.namelist() if p.startswith("skills/")) != sorted(expected):
        raise ValueError(f"Unexpected skills in {name}")
    for path in expected:
        text = (folder / path).read_text(encoding="utf-8")
        if name == NAME:
            current = ET.parse(source / "Directory.Build.props").findtext("PropertyGroup/Version")
            for target in re.findall(r"\]\(\.\./\.\./docs/([^#)]+)", text):
                if not (source / "docs" / target).is_file():
                    raise ValueError(f"Missing guide {target}")
            text = text.replace("](../../docs/", f"]({readme_base(commit)}docs/").replace(current, version)
        else:
            for doc in ("README.md", "README.ja.md"):
                archive.getinfo(doc)
        if archive.read(path).decode("utf-8-sig").splitlines() != text.splitlines():
            raise ValueError(f"Outdated {path}")


def verify_release(package, source, expected):
    """配布ワークフローの照合値と、タグの作業ツリーで再ビルドした内容を使う。"""
    from hashlib import sha256
    from verify_usage import check_links

    version = ET.parse(source / "Directory.Build.props").findtext(".//Version")
    if not re.fullmatch(r"\d+\.\d+\.\d+", version or "") or package.name != f"{NAME}.{version}.nupkg":
        raise ValueError("正式版のバージョンとファイル名を確認してください。")
    digest = sha256(package.read_bytes()).hexdigest()
    if digest != expected.lower():
        raise ValueError("配布物の SHA-256 が一致しません。")
    tag = ("structuralview/" if is_monorepo(source) or (source / "eng/products.json").is_file() else "") + f"v{version}"
    commit, head = subprocess.check_output(
        ["git", "rev-parse", f"refs/tags/{tag}^{{commit}}", "HEAD"], cwd=source, text=True).splitlines()
    if commit != head:
        raise ValueError("配布タグと HEAD が一致しません。")
    verify_distribution(package, source)
    check_links(package, source)
    print(tag, commit, digest, package.name)


def verify_terms(metadata):
    def values(name):
        return [field.text for field in metadata.findall("./{*}metadata/{*}" + name)]

    licenses = metadata.findall("./{*}metadata/{*}license")
    if (len(licenses) != 1 or licenses[0].get("type") != "expression" or licenses[0].text != "MIT"
            or values("copyright") != [COPYRIGHT]):
        raise RuntimeError("パッケージの利用条件または著作権表示が一致しません。")
    # NuGet が旧クライアント向けにライセンス式から補う URL も照合する。
    if values("licenseUrl") not in ([], ["https://licenses.nuget.org/MIT"]):
        raise RuntimeError("パッケージの利用条件の URL が一致しません。")
    acceptance = values("requireLicenseAcceptance")
    if len(acceptance) > 1 or (acceptance and (acceptance[0] or "").strip().lower() != "false"):
        raise RuntimeError("パッケージの利用条件への同意設定を確認してください。")


def verify_distribution(package: Path, source: Path, *, online=False):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=source, text=True).strip()
    version = ET.parse(source / "Directory.Build.props").findtext(".//Version")
    description = ET.parse(source / "src/StructuralView/StructuralView.csproj").findtext(".//Description")
    # プレリリース版を別の作業ツリーで再検査するときだけ従来の外部 PDB を許す。
    legacy = source != Path(__file__).resolve().parents[1] and version == "0.3.0-alpha.1"
    runtime = source / "src/StructuralView/bin/Release/net10.0"
    generator = source / "src/StructuralView.Generator/bin/Release/netstandard2.0"
    payload = {"LICENSE": source / "LICENSE",
               "lib/net10.0/Immutive.StructuralView.dll": runtime / "Immutive.StructuralView.dll",
               "lib/net10.0/Immutive.StructuralView.xml": runtime / "Immutive.StructuralView.xml",
               "analyzers/dotnet/cs/Immutive.StructuralView.Generator.dll": generator / "Immutive.StructuralView.Generator.dll"}
    project = source / "src/StructuralView"
    readmes = {"README.md"}
    if (project / "README.ja.md").is_file():
        readmes.add("README.ja.md")
    expected = set(payload) | readmes | {NAME + ".nuspec",
                       "[Content_Types].xml", "_rels/.rels"}
    with ZipFile(package) as archive:
        # Historical tags predate the pack target.
        if "PackConsumerSkill" in (project / "StructuralView.csproj").read_text(encoding="utf-8"):
            verify_skills(archive, source, NAME, version, commit)
            expected.update({"skills/structuralview/SKILL.md", "skills/structuralview/SKILL.ja.md"})
        paths = archive.namelist()
        props = [name for name in paths if re.fullmatch(
            r"package/services/metadata/core-properties/[^/]+\.psmdcp", name)]
        if len(props) != 1 or len(paths) != len(expected) + 1 or set(paths) != expected.union(props):
            raise RuntimeError("パッケージの同梱ファイルを確認してください。")
        metadata = ET.fromstring(archive.read(NAME + ".nuspec"))
        verify_terms(metadata)
        repo = metadata.find(".//{*}repository")
        for name, value in [("id", NAME), ("authors", "P-tan"), ("version", version),
                            ("description", description), ("readme", "README.md")]:
            if metadata.findtext(".//{*}" + name) != value:
                raise RuntimeError("パッケージの登録情報が一致しません。 " + name)
        if (repo is None or repo.get("url") != repository_for(source) or repo.get("type") != "git"
                or repo.get("commit") != commit or metadata.findall(".//{*}dependency")):
            raise RuntimeError("ビルド元または依存関係が一致しません。")
        for name, built in payload.items():
            data = archive.read(name)
            if data != built.read_bytes():
                raise RuntimeError("同梱ファイルとビルド結果が一致しません。 " + name)
            if name.endswith(".xml"):
                docs = ET.fromstring(data)
                members = [node.get("name") for node in docs.findall("./members/member")]
                if (docs.findtext("assembly/name") != NAME or not all(members) or len(set(members)) != len(members)
                        or not {"T:" + NAME + "." + item for item in
                                ("StructureSchema`1", "StructureTree", "StructureComparison", "StructureStyle")} <= set(members)):
                    raise RuntimeError("XML ドキュメントのアセンブリ名と公開メンバーを確認してください。")
            if not legacy or not name.endswith(".dll"):
                continue
            # CodeView の RSDS、GUID (16)、age (4) に続く UTF-8 の PDB 名を調べる。
            paths = re.findall(rb"RSDS.{20}([^\0]+\.pdb)\0", data, re.S)
            if len(paths) != 1 or not paths[0].replace(b"\\", b"/").startswith(b"/_/src/"):
                raise RuntimeError("デバッグ情報のパスが正規化されていません。 " + name)
        for name in readmes:
            text = archive.read(name).decode("utf-8-sig").replace("\r\n", "\n")
            template = (project / name).read_text(encoding="utf-8-sig")
            for other in readmes - {name}:
                base = readme_base(commit) + "src/StructuralView/"
                template = template.replace(f"]({other})", f"]({base}{other})")
            if text.strip() != template.replace("/main/", "/" + commit + "/").strip():
                raise RuntimeError(f"同梱 {name} とソースまたは参照先のコミットが一致しません。")
    if not legacy:
        verify_source_link(package, source, commit, online=online)
