"""同じコミットを二つの作業ツリーでパックし、利用者に届く内容が再現することを調べる。"""
import argparse
from hashlib import sha256
from pathlib import Path
import subprocess
import tempfile
from zipfile import ZipFile

from verify_distribution import repository_for, verify_distribution
from verify_source_link import PRODUCT, is_monorepo


def contents(package):
    # NuGet が生成する ZIP 時刻・リレーションの識別子は再現性の対象外。
    with ZipFile(package) as archive:
        paths = [name for name in archive.namelist() if name.startswith(("lib/", "analyzers/", "skills/"))
                 or name.endswith(".nuspec") or name in ("README.md", "README.ja.md", "LICENSE")]
        if len(set(paths)) != len(paths) or not paths:
            raise ValueError("配布物の欠損または重複があります。")
        return {name: sha256(archive.read(name)).hexdigest() for name in sorted(paths)}


def compare(first, second):
    left, right = contents(first), contents(second)
    differs = [key for key in sorted(set(left) | set(right)) if left.get(key) != right.get(key)]
    if differs:
        raise ValueError(f"再ビルドが一致しません {differs}")
    for name, digest in left.items():
        print(digest, name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path, help="現在のコミットの Release ビルドで作ったパッケージ")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    verify_distribution(args.package, root)
    with tempfile.TemporaryDirectory() as folder:
        checkout = Path(folder) / "rebuild"
        source = checkout / PRODUCT if is_monorepo(root) else checkout
        feed = Path(folder) / "feed"
        subprocess.run(["git", "worktree", "add", "--detach", checkout, "HEAD"], cwd=root, check=True)
        try:
            subprocess.run(["dotnet", "pack", "src/StructuralView", "-c", "Release",
                            "-warnaserror", "-p:RepositoryUrl=" + repository_for(source), "-o", feed], cwd=source, check=True)
            other, = feed.glob("*.nupkg")
            verify_distribution(other, source)
            compare(args.package, other)
        finally:
            subprocess.run(["git", "worktree", "remove", checkout], cwd=root, check=True)


if __name__ == "__main__":
    main()
