"""タグのソースから 1 個だけ作り、配布するファイルを別のアプリで検証する。"""
import argparse
from hashlib import sha256
from pathlib import Path
import subprocess
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from verify import PACKAGE_ID, consume, run, verify_package


def pack(source, tag, output):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=source, text=True).strip()
    tagged = subprocess.check_output(
        ["git", "rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}"], cwd=source, text=True).strip()
    if commit != tagged:
        raise RuntimeError("指定したタグとソースが一致しません。")
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=source):
        raise RuntimeError("作業ツリーに未コミットの変更があります。")
    output.mkdir(parents=True, exist_ok=False)
    run("dotnet", "build", "src/StructuralView", "-c", "Release", "-warnaserror", cwd=source)
    version = verify_package(output, source, online=True)
    package = output / f"{PACKAGE_ID}.{version}.nupkg"
    if tag != f"v{version}":
        raise RuntimeError("タグとパッケージの版が一致しません。")
    with ZipFile(package) as archive:
        metadata = ET.fromstring(archive.read(PACKAGE_ID + ".nuspec"))
        if (metadata.findtext(".//{*}authors") != "P-tan"
                or metadata.find(".//{*}repository").get("commit") != commit):
            raise RuntimeError("パッケージの作成者またはコミットが一致しません。")
    digest = sha256(package.read_bytes()).hexdigest()
    for native in (False, True):
        consume(native, package=package, source=source)
    if digest != sha256(package.read_bytes()).hexdigest():
        raise RuntimeError("検証中にパッケージが変わりました。")
    print(digest, package.name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("tag")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    pack(args.source.resolve(), args.tag, args.output.resolve())
