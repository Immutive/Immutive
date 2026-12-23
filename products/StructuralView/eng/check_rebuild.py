"""同じコミットを二つの作業ツリーでパックし、利用者に届く内容が再現することを調べる。"""
import argparse
from hashlib import sha256
from pathlib import Path
import subprocess
import tempfile
from zipfile import ZipFile

from verify_distribution import verify_distribution


def contents(package):
    # NuGet が生成する ZIP 時刻・リレーションの識別子は再現性の対象外。
    with ZipFile(package) as archive:
        paths = [name for name in archive.namelist() if name.startswith(("lib/", "analyzers/"))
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
        source = Path(folder) / "rebuild"
        feed = Path(folder) / "feed"
        subprocess.run(["git", "worktree", "add", "--detach", source, "HEAD"], cwd=root, check=True)
        try:
            subprocess.run(["dotnet", "pack", "src/StructuralView", "-c", "Release",
                            "-warnaserror", "-o", feed], cwd=source, check=True)
            other, = feed.glob("*.nupkg")
            verify_distribution(other, source)
            compare(args.package, other)
        finally:
            subprocess.run(["git", "worktree", "remove", source], cwd=root, check=True)


if __name__ == "__main__":
    main()
