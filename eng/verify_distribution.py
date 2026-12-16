"""配布する ZIP の内容と、ビルド元のコミットを突き合わせる。"""
from pathlib import Path
import re
import subprocess
from xml.etree import ElementTree as ET
from zipfile import ZipFile

REPOSITORY = "https://github.com/Immutive/StructuralView"
NAME = "Immutive.StructuralView"


def verify_terms(metadata):
    # 現在の配布設定に利用条件の指定はない。採用時に同梱物と期待する登録情報を一緒に更新する。
    for name in ("license", "licenseUrl", "copyright"):
        if metadata.find(".//{*}" + name) is not None:
            raise RuntimeError("パッケージに想定外の利用条件があります。 " + name)
    acceptance = metadata.findall(".//{*}requireLicenseAcceptance")
    if len(acceptance) > 1 or (acceptance and (acceptance[0].text or "").strip().lower() != "false"):
        raise RuntimeError("パッケージの利用条件への同意設定を確認してください。")


def verify_distribution(package: Path, source: Path):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=source, text=True).strip()
    version = ET.parse(source / "Directory.Build.props").findtext(".//Version")
    runtime = source / "src/StructuralView/bin/Release/net10.0"
    generator = source / "src/StructuralView.Generator/bin/Release/netstandard2.0"
    payload = {"lib/net10.0/Immutive.StructuralView.dll": runtime / "Immutive.StructuralView.dll",
               "lib/net10.0/Immutive.StructuralView.xml": runtime / "Immutive.StructuralView.xml",
               "analyzers/dotnet/cs/Immutive.StructuralView.Generator.dll": generator / "Immutive.StructuralView.Generator.dll"}
    expected = set(payload) | {NAME + ".nuspec", "README.md",
                       "[Content_Types].xml", "_rels/.rels"}
    with ZipFile(package) as archive:
        paths = archive.namelist()
        props = [name for name in paths if re.fullmatch(
            r"package/services/metadata/core-properties/[^/]+\.psmdcp", name)]
        if len(props) != 1 or len(paths) != len(expected) + 1 or set(paths) != expected.union(props):
            raise RuntimeError("パッケージの同梱ファイルを確認してください。")
        metadata = ET.fromstring(archive.read(NAME + ".nuspec"))
        verify_terms(metadata)
        repo = metadata.find(".//{*}repository")
        for name, value in [("id", NAME), ("authors", "P-tan"), ("version", version),
                            ("readme", "README.md")]:
            if metadata.findtext(".//{*}" + name) != value:
                raise RuntimeError("パッケージの登録情報が一致しません。 " + name)
        if (repo is None or repo.get("url") != REPOSITORY or repo.get("type") != "git"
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
            if not name.endswith(".dll"):
                continue
            # CodeView の RSDS、GUID (16)、age (4) に続く UTF-8 の PDB 名を調べる。
            paths = re.findall(rb"RSDS.{20}([^\0]+\.pdb)\0", data, re.S)
            if len(paths) != 1 or not paths[0].replace(b"\\", b"/").startswith(b"/_/src/"):
                raise RuntimeError("デバッグ情報のパスが正規化されていません。 " + name)
        text = archive.read("README.md").decode("utf-8-sig").replace("\r\n", "\n")
        template = (source / "src/StructuralView/README.md").read_text(encoding="utf-8-sig")
        if text.strip() != template.replace("/main/", "/" + commit + "/").strip():
            raise RuntimeError("同梱 README とソースまたは参照先のコミットが一致しません。")
