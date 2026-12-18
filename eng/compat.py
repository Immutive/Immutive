"""配布パッケージを参照した利用側で、公開 API・生成した型・診断を比較する。"""
import argparse
from collections import Counter
import difflib
from hashlib import sha256
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from verify_matrix import TARGETS, launch

SAMPLE = Path(__file__).resolve().parent / "compat"
PACKAGE = "Immutive.StructuralView"
BASE = "0.2.0"
BINARY_BASE = "0.3.0"
REPORT_BASE = "0.4.0"
CONTRACTS = ("api", "generated", "diagnostics")
EXECUTABLE = Path("bin/Release/net10.0/Compatibility.dll")


def build_consumer(root, package, *, baseline=None, target="net10.0"):
    root.mkdir()
    feed = root / "feed"
    feed.mkdir()
    with ZipFile(package) as archive:
        metadata = ET.fromstring(archive.read(PACKAGE + ".nuspec"))
        version = metadata.findtext(".//{*}version")
        if (metadata.findtext(".//{*}id") != PACKAGE or not re.fullmatch(r"[0-9A-Za-z.+-]+", version or "")
                or (baseline is not None and version != baseline)):
            raise ValueError(f"{package} のパッケージ ID またはバージョンが不正です。")
        assembly = "StructuralView" if baseline == BASE else PACKAGE
        generator = archive.extract(f"analyzers/dotnet/cs/{assembly}.Generator.dll", root)
    shutil.copy(package, feed / f"{PACKAGE}.{version}.nupkg")
    for name in ("Compatibility.csproj", "Program.cs", "Contracts.cs"):
        shutil.copy(SAMPLE / name, root)
    (root / "global.json").write_text(json.dumps({"sdk": {
        "version": target.removeprefix("net") + ".100", "rollForward": "latestFeature", "allowPrerelease": False
    }}), encoding="utf-8")
    (root / "NuGet.Config").write_text("""<configuration>
  <packageSources><clear /><add key="local" value="feed" /></packageSources>
  <fallbackPackageFolders><clear /></fallbackPackageFolders>
</configuration>""", encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-warnaserror", "-p:ConsumerVersion=" + version,
                    "-p:ConsumerTarget=" + target, f"-p:Candidate={str(baseline is None).lower()}",
                    f"-p:BinaryClient={str(baseline in (BINARY_BASE, REPORT_BASE)).lower()}",
                    f"-p:ReportClient={str(baseline == REPORT_BASE).lower()}",
                    "-p:RestorePackagesPath=" + str(root / "packages")],
                   cwd=root, check=True)
    restored = root / "packages" / PACKAGE.lower() / version / f"{PACKAGE.lower()}.{version}.nupkg"
    if restored.read_bytes() != package.read_bytes():
        raise RuntimeError("利用側が復元したファイルと検査対象のパッケージが異なります。")
    return version, generator


def inspect(root, package, *, baseline=None):
    version, generator = build_consumer(root, package, baseline=baseline)
    subprocess.run(["dotnet", EXECUTABLE, "inspect", generator], cwd=root, check=True)
    return version


def check_binary(root, previous, candidate, baseline):
    def runtime(package):
        with ZipFile(package) as archive:
            return archive.read(f"lib/net10.0/{PACKAGE}.dll")

    published = runtime(previous)
    replacement = runtime(candidate)
    for target in TARGETS:
        client = root / f"{baseline}-{target}"
        build_consumer(client, previous, baseline=baseline, target=target)
        executable = client / "bin/Release" / target / EXECUTABLE.name
        compiled = executable.read_bytes()
        library = executable.with_name(PACKAGE + ".dll")

        def run(expected, save, restore, flags):
            subprocess.run([*launch(executable, target), "binary", sha256(expected).hexdigest(), save, restore, flags],
                           cwd=client, check=True)

        # アプリと生成モデルは一度だけビルドする。実行時 DLL だけを差し替え、毎回別プロセスで読む。
        run(published, "published.json", "published.json", "save-all")
        library.write_bytes(replacement)
        run(replacement, "candidate.json", "published.json", "save-bit")
        library.write_bytes(published)
        run(published, "published.json", "candidate.json", "reject-bit" if baseline == BINARY_BASE else "restore-bit")
        if executable.read_bytes() != compiled:
            raise RuntimeError(f"{target} で利用側のバイナリが変更されました。")
        print(f"{target} v{baseline} の利用側で候補版の DLL と選択の相互復元を確認しました。", flush=True)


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
    parser.add_argument("--binary-baseline", type=Path, help=f"{BINARY_BASE} でビルドした利用側を候補版の DLL で実行する")
    parser.add_argument("--report-baseline", type=Path, help=f"{REPORT_BASE} の利用側で列挙キーと JSON・XML 出力を確認する")
    parser.add_argument("--update", action="store_true", help="候補版との差分を更新する")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as folder:
        current = Path(folder) / "current"
        previous = Path(folder) / "previous" if args.baseline else None
        version = inspect(current, args.package)
        if args.binary_baseline:
            check_binary(Path(folder), args.binary_baseline, args.package, BINARY_BASE)
        if args.report_baseline:
            check_binary(Path(folder), args.report_baseline, args.package, REPORT_BASE)
            # During development the quick start still targets the last published package.
            # 開発版の期間は最初の比較で直近の配布版を使う。正式版では配布候補自体を検査する。
            if "-" in version:
                from verify_usage import verify_quick_start
                verify_quick_start(args.report_baseline, REPORT_BASE)
        if previous:
            inspect(previous, args.baseline, baseline=BASE)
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
