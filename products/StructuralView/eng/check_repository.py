"""ビルド前に、版、警告の扱い、検査用ツールと配布物の境界を確認する。"""
from pathlib import Path
import re
from xml.etree import ElementTree as ET

NAME = "Immutive.StructuralView"
ROOT = Path(__file__).resolve().parents[1]
VERSION = re.compile(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?")


def parse_version(text):
    match = VERSION.fullmatch(text)
    if not match or any(len(p) > 1 and p.startswith("0") and p.isdigit()
                        for p in (match[4] or "").split(".")):
        raise ValueError(f"パッケージの版を確認してください {text!r}")
    return tuple(int(match[i]) for i in (1, 2, 3))


def check_project(file, *, product=False):
    project = ET.parse(file)
    for node in project.iter():
        if node.tag in ("NoWarn", "WarningsNotAsErrors") or (
            node.tag == "TreatWarningsAsErrors" and node.text != "true"
        ):
            raise ValueError(f"警告の扱いが変わっています {file}: {node.tag}")
        if product and (node.tag == "PackageReference" or (
            node.tag == "ProjectReference" and
            (node.get("ReferenceOutputAssembly") != "false" or node.get("OutputItemType") != "Analyzer"
             or node.get("PrivateAssets") != "all")
        )):
            raise ValueError(f"実行時ライブラリの参照を確認してください {node.get('Include')}")
    return project


def check_project_list(root, projects):
    found = {p for d in ("src", "tests", "examples", "benchmarks")
             for p in (root / d).glob("*/*.csproj")}
    # 競合製品の依存は手動計測時にだけ復元する。通常の性能検査はソリューションに含める。
    manual = root / "benchmarks/Competitors/Competitors.csproj"
    if manual not in found or manual in projects:
        raise ValueError(f"手動測定用のプロジェクトをソリューション外に置いてください {manual}")
    different = (found - {manual}) ^ set(projects)
    if different:
        raise ValueError(f"プロジェクト一覧とソリューションが一致しません {sorted(different)}")


def check_repository(root=ROOT):
    props = check_project(root / "Directory.Build.props")
    if props.findtext("PropertyGroup/TreatWarningsAsErrors") != "true":
        raise ValueError("全プロジェクトで警告をエラーにする必要があります。")
    version = props.findtext("PropertyGroup/Version", "")
    parse_version(version)
    required = {"src/StructuralView/README.md": f"# {NAME} {version}\n",
                "src/StructuralView/README.ja.md": f"# {NAME} {version}\n",
                "skills/structuralview/SKILL.md": f"{NAME}.{version}.nupkg",
                "docs/package-usage.md": f"{NAME}.{version}.nupkg"}
    for source, text in required.items():
        if text not in (root / source).read_text(encoding="utf-8"):
            raise ValueError(f"{source} の版が {version} と一致しません。")
    product = root / "src/StructuralView/StructuralView.csproj"
    generator = root / "src/StructuralView.Generator/StructuralView.Generator.csproj"
    for folder in ("src", "eng", "tests", "examples", "benchmarks"):
        for path in (root / folder).rglob("*"):
            if not (path.name in ("Directory.Build.props", "Directory.Build.targets") or path.suffix == ".csproj"):
                continue
            if any(part in ("bin", "obj", "StrykerOutput") for part in path.relative_to(root).parts):
                continue
            tree = check_project(path, product=path in (product, root / "src/Immutive.Invariants/Immutive.Invariants.csproj"))
            if path in (product, generator):
                name = NAME if path == product else NAME + ".Generator"
                if any(tree.findtext(".//" + field) != name for field in ("AssemblyName", "RootNamespace")):
                    raise ValueError(f"{path} のアセンブリ名とルート名前空間は {name} を指定してください。")
    print(f"{NAME} {version} の警告設定、参照、導入手順を確認しました。")


if __name__ == "__main__":
    check_repository()
