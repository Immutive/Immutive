"""レビュー済みの単一の C# 初稿を、固定した課題とローカルの nupkg で採点する。"""
import argparse
from hashlib import sha256
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
NAME = "Immutive.StructuralView"


def score(package, answer, expected):
    with ZipFile(package) as archive:
        version = ET.fromstring(archive.read(NAME + ".nuspec")).findtext(".//{*}version")
    if not re.fullmatch(r"[0-9A-Za-z.+-]+", version or ""):
        raise ValueError("パッケージの版を確認してください。")
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        feed = root / "feed"
        feed.mkdir()
        shutil.copyfile(package, feed / f"{NAME}.{version}.nupkg")
        shutil.copyfile(HERE.parents[1] / "global.json", root / "global.json")
        shutil.copyfile(HERE / "Score.cs", root / "Score.cs")
        (root / "Answer.cs").write_bytes(answer)
        (root / "Trial.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    <OutputType>Exe</OutputType><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="{NAME}" Version="[{version}]" /></ItemGroup>
</Project>""", encoding="utf-8")
        subprocess.run(["dotnet", "build", "-c", "Release", "-warnaserror", "--source", feed,
                        f"-p:RestorePackagesPath={root / 'packages'}"], cwd=root, check=True)
        for target in ("net10.0", "net11.0"):
            status = subprocess.run(["dotnet", "--roll-forward", "LatestPatch",
                                     f"bin/Release/{target}/Trial.dll"], cwd=root, timeout=30).returncode
            if status != expected:
                raise RuntimeError(f"{target} の終了状態 {status}、期待値 {expected}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--answer", type=Path, help="レビュー済みの Answer.cs")
    args = parser.parse_args()
    print("package", sha256(args.package.read_bytes()).hexdigest(), flush=True)
    reference = (HERE / "Reference.cs").read_bytes()
    score(args.package, reference, 0)
    score(args.package, reference.replace(b".SaveSelection();", b'.SaveSelection() + "x";'), 2)
    if args.answer:
        code = args.answer.read_bytes()
        print("answer", sha256(code).hexdigest(), flush=True)
        score(args.package, code, 0)
