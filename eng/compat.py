"""配布パッケージを参照した利用側で、公開 API・生成した型・診断を比較する。"""
import argparse
from collections import Counter
import difflib
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile

SAMPLE = Path(__file__).resolve().parent / "compat"
PACKAGE = "Immutive.StructuralView"
BASE = "0.2.0"
CONTRACTS = ("api", "generated", "diagnostics")
EXECUTABLE = Path("bin/Release/net10.0/Compatibility.dll")


def inspect(root, package, *, candidate):
    root.mkdir()
    feed = root / "feed"
    feed.mkdir()
    with ZipFile(package) as archive:
        metadata = ET.fromstring(archive.read(PACKAGE + ".nuspec"))
        version = metadata.findtext(".//{*}version")
        if (metadata.findtext(".//{*}id") != PACKAGE or not re.fullmatch(r"[0-9A-Za-z.+-]+", version or "")
                or (not candidate and version != BASE)):
            raise ValueError(f"{package} のパッケージ ID またはバージョンが不正です。")
        assembly = PACKAGE if candidate else "StructuralView"
        generator = archive.extract(f"analyzers/dotnet/cs/{assembly}.Generator.dll", root)
    shutil.copy(package, feed / f"{PACKAGE}.{version}.nupkg")
    for name in ("Compatibility.csproj", "Program.cs", "Contracts.cs"):
        shutil.copy(SAMPLE / name, root)
    (root / "global.json").write_text(json.dumps({"sdk": {
        "version": "10.0.100", "rollForward": "latestFeature", "allowPrerelease": False
    }}), encoding="utf-8")
    (root / "NuGet.Config").write_text("""<configuration>
  <packageSources><clear /><add key="local" value="feed" /></packageSources>
  <fallbackPackageFolders><clear /></fallbackPackageFolders>
</configuration>""", encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-warnaserror", "-p:ConsumerVersion=" + version,
                    f"-p:Candidate={str(candidate).lower()}", "-p:RestorePackagesPath=" + str(root / "packages")],
                   cwd=root, check=True)
    restored = root / "packages" / PACKAGE.lower() / version / f"{PACKAGE.lower()}.{version}.nupkg"
    if restored.read_bytes() != package.read_bytes():
        raise RuntimeError("利用側が復元したファイルと検査対象のパッケージが異なります。")
    subprocess.run(["dotnet", EXECUTABLE, "inspect", generator], cwd=root, check=True)
    return version


def read(path):
    return path.read_text(encoding="utf-8").splitlines()


def check(path, actual):
    expected = read(path)
    if expected != actual:
        print("\n".join(difflib.unified_diff(expected, actual, path.name, "検査結果", lineterm="")))
        raise RuntimeError(f"{path.name} と一致しません。公開 API、生成結果、移行手順を確認してください。")


def compare(candidate, baseline, update):
    if baseline:
        for name in CONTRACTS:
            path = SAMPLE / BASE / (name + ".txt")
            check(path, read(baseline / path.name))
    for name in CONTRACTS:
        path = SAMPLE / BASE / (name + ".txt")
        previous = Counter(read(path))
        current = Counter(read(candidate / path.name))
        removed, added = previous - current, current - previous
        changes = ["- " + item for item in sorted(removed.elements())]
        changes.extend("+ " + item for item in sorted(added.elements()))
        print(f"{name}: 削除 {sum(removed.values())} 件、追加 {sum(added.values())} 件")
        delta = SAMPLE / (name + ".diff")
        if update:
            delta.write_text("".join(item + "\n" for item in changes), encoding="utf-8")
        else:
            check(delta, changes)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path, help="候補版の nupkg")
    parser.add_argument("--baseline", type=Path, help=f"{BASE} の nupkg もビルドと実行で照合する")
    parser.add_argument("--update", action="store_true", help="候補版との差分を更新する")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as folder:
        current = Path(folder) / "current"
        previous = Path(folder) / "previous" if args.baseline else None
        version = inspect(current, args.package, candidate=True)
        if previous:
            inspect(previous, args.baseline, candidate=False)
            for source, destination in ((previous, current), (current, previous)):
                subprocess.run(["dotnet", EXECUTABLE, source / "selection.json"], cwd=destination, check=True)
            subprocess.run(["dotnet", EXECUTABLE, "downgrade", current / "extended.json"], cwd=previous, check=True)
            # 旧版のコンパイル済み利用者は旧名を参照する。候補版だけを置いて解決不能を確認する。
            old = previous / EXECUTABLE.with_name("StructuralView.dll")
            old.rename(previous / old.name)
            runtime = EXECUTABLE.with_name(PACKAGE + ".dll")
            shutil.copyfile(current / runtime, previous / runtime)
            subprocess.run(["dotnet", EXECUTABLE, "binding"], cwd=previous, check=True)
            # 同じ利用側ソースを候補版で再ビルドし、旧版の選択を使って実行する。
            subprocess.run(["dotnet", "build", "-c", "Release", "-t:Rebuild", "-warnaserror",
                            "-p:ConsumerVersion=" + version,
                            "-p:RestoreSources=" + str(current / "feed"),
                            "-p:RestorePackagesPath=" + str(previous / "packages")], cwd=previous, check=True)
            subprocess.run(["dotnet", EXECUTABLE, "selection.json"], cwd=previous, check=True)
        compare(current, previous, args.update)


if __name__ == "__main__":
    main()
