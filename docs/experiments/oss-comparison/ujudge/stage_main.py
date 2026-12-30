"""Use only on an isolated evaluation copy after freezing the submission."""
import argparse
import hashlib
from pathlib import Path
import subprocess

VERSION = {
    23834: ("b575c9b5d57c378c4eca3e33532c122ad10b1ba0", "25bf094d5c9f94f62d2c3cf75e8fc4965ed58660"),
    23967: ("4e69597ba2397a00c090da73230ce92497e48ef9", "b4bf70737d6e967a1057f50b16a08d0a4bc3404d"),
    24441: ("94ebc76d59f37172bff9fc14078ef8257824e7fd", "f1b0ba54ff367ee55f9669637c7bac5e68319cf0"),
}
UNIT = "tests/Umbraco.Tests.UnitTests/"
DB = "tests/Umbraco.Tests.Integration/"
TARGETS = {
    23834: {
        UNIT + "Umbraco.Infrastructure/Persistence/CommandTimeoutResolverTests.cs": None,
        UNIT + "Umbraco.Infrastructure/Persistence/UmbracoDatabaseTests.cs": "unit",
    },
    23967: {
        UNIT + "Umbraco.Core/Services/DocumentUrlAliasServiceTests.cs": "unit",
        DB + "Umbraco.Core/Services/DocumentUrlAliasServiceTests.cs": "db",
        DB + "Umbraco.Core/Routing/ContentFinderByUrlAliasTests.cs": None,
    },
    24441: {
        UNIT + "Umbraco.Infrastructure/BackgroundJobs/Jobs/WebhookFiringTests.cs": "unit",
        DB + "Umbraco.Core/Services/WebhookServiceTests.cs": "db",
    },
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pr", type=int, choices=VERSION)
    parser.add_argument("source", type=Path)
    parser.add_argument("copy", type=Path)
    parser.add_argument("--independent-only", action="store_true")
    parser.add_argument("--replace-adapted-fixture", action="store_true")
    args = parser.parse_args()
    base, ref = VERSION[args.pr]
    root = args.copy.resolve(strict=True)
    source = args.source.resolve(strict=True)
    if root == source or source in root.parents or root in source.parents:
        parser.error("use a separate disposable copy")
    metadata = root / ".git"
    if metadata.exists() or metadata.is_symlink():
        if not metadata.is_dir() or metadata.is_symlink():
            parser.error("shared or linked repository")
        def local(*opts):
            return subprocess.check_output(["git", "-C", str(root), *opts]).decode().strip()

        if (local("remote") or local("rev-list", "--all", "--count") != "1"
                or Path(local("rev-parse", "--absolute-git-dir")) != metadata):
            parser.error("expected a local single-commit copy without remotes")

    def git(*opts):
        return subprocess.check_output(["git", "-C", str(args.source), *opts])

    if git("log", "-1", "--format=%P", ref).decode().strip() != base:
        parser.error("wrong parent")
    for path in ("LICENSE.md", "NOTICES.txt"):
        if (root / path).read_bytes() != git("show", base + ":" + path):
            parser.error("notice missing or changed: " + path)
    paths = TARGETS[args.pr]
    if set(git("diff", "--name-only", base, ref, "--", "tests").decode().splitlines()) != set(paths):
        parser.error("unexpected upstream tests")
    planned = {}
    for name, kind in paths.items():
        if args.independent_only and not kind:
            continue
        dest = root / name
        if dest.resolve() != dest or not dest.parent.parent.is_dir():
            parser.error("invalid destination: " + name)
        prior = dest.read_bytes() if dest.is_file() else None
        initial = git("show", base + ":" + name) if git("ls-tree", base, "--", name) else None
        official = git("show", ref + ":" + name)
        data = prior if args.independent_only else official
        if kind:
            piece = Path(__file__).parent / str(args.pr) / (kind + ".cs.inc")
            before, end, suffix = data.rpartition(b"}")
            if not end or suffix.strip() or (args.independent_only and b"Independent501" in data):
                parser.error("invalid fixture: " + name)
            data = before + b"\n" + piece.read_bytes() + end + suffix
        if prior == data:
            continue
        if prior is not None and dest.stat().st_nlink != 1:
            parser.error("shared copy: " + name)
        if prior not in (initial, official) and not (prior and args.replace_adapted_fixture):
            parser.error("review and freeze adapted tests first: " + name)
        planned[dest] = data
    for dest, data in planned.items():
        dest.parent.mkdir(exist_ok=True)
        dest.write_bytes(data)
        if dest.read_bytes() != data:
            parser.error("write mismatch")
        print(hashlib.sha256(data).hexdigest(), dest.relative_to(root))


if __name__ == "__main__":
    main()
