"""Collect just the pinned C# sources. Do not import upstream projects or run their build scripts."""
import argparse
import hashlib
from io import BytesIO
import subprocess
import tempfile
from pathlib import Path

# Upstream sources and licenses: https://github.com/{repo}/blob/{commit}/{license_file}
# No third-party sources are part of this spike. Entries in each .paths list are relative to prefix.
SOURCES = [
    # Apache-2.0, LICENSE.txt
    ("Noda", "nodatime/nodatime", "e56daa2599a4d1917065c015bda923e7a352a236",
     "src/NodaTime/", "field-sources/nodatime",
     "fb9d03b0f0d700032b0fedf69b7fdff877480d06c1c736d436f633e622e56f2c"),
    # BSD terms, LICENSE and LICENSE.LEDGER
    ("Ledger", "dmitry-merzlyakov/nledger", "2374b410486fb84d09c612db42dcbb54a3056830",
     "Source/NLedger/", "field-sources/nledger",
     "c3c4a7d48275d1fdbf60f756a36a7a9d0866a21fff6c4f2afa5e0e2c7a0a7fd8"),
    # nopCommerce Public License 4, LICENSE.md
    ("Nop", "nopSolutions/nopCommerce", "ed8c087e9887c0f7854b976b412ce2c61dbc983c",
     "src/Libraries/", "field-apps/nop",
     "df20542f8c973123e01f80e5c48157f6d7cc13247beb27b0e0c382f982bb88ed"),
    # Apache-2.0, LICENSE
    ("Lean", "QuantConnect/Lean", "8f3a94490795b18b1d72efd5c94e61136236d465",
     "", "field-apps/lean-flat",
     "35bfad18b23e104f3ad1824f6c412b5d45cd7a992870520759ba0b60e411e5a2"),
    # AGPL-3.0, LICENSE
    ("Smart", "smartstore/Smartstore", "9eefc7074e60034cf6d46384b1b4b7595b9b68ad",
     "", "field-apps/smart-flat",
     "719ddf5021908801b5eb27fa32af77e59cd42a736168916cecab47a1c25c84e9"),
]


def fetch(repo, commit, paths):
    # Fetch only trees and the listed blobs. No checkout, clean/smudge filters or line-ending conversions.
    with tempfile.TemporaryDirectory() as root:
        def git(*args, data=None):
            return subprocess.run(["git", *args], cwd=root, input=data, stdout=subprocess.PIPE, check=True).stdout

        git("init", "-q", "--bare", "--object-format=sha1")
        git("remote", "add", "origin", f"https://github.com/{repo}.git")
        git("fetch", "-q", "--depth=1", "--no-tags", "--filter=blob:none", "origin", commit)
        tree = git("ls-tree", "-r", "-z", commit, "--", *paths)
        ids = {}
        for entry in tree.rstrip(b"\0").split(b"\0"):
            info, path = entry.split(b"\t", 1)
            ids[path.decode()] = info.split()[2]
        wanted = b"".join(ids[p] + b"\n" for p in paths)
        git("fetch", "-q", "--no-tags", "--no-write-fetch-head", "--filter=blob:none", "--stdin", "origin", data=wanted)
        blobs = BytesIO(git("cat-file", "--batch", data=wanted))
        files = {}
        for p in paths:
            oid, kind, size = blobs.readline().split()
            files[p] = blobs.read(int(size))
            if oid != ids[p] or kind != b"blob" or blobs.read(1) != b"\n":
                raise ValueError(f"Unexpected object for {p}")
        return files


def prepare(output, local):
    output.mkdir(parents=True, exist_ok=True)
    for name, repo, commit, prefix, folder, expected in SOURCES:
        entries = (Path(__file__).parent / "inputs" / (name + ".paths")).read_text(encoding="utf-8").splitlines()
        paths = [prefix + entry for entry in entries]
        if len(set(paths)) != len(paths) or any(Path(p).is_absolute() or ".." in Path(p).parts or not p.endswith(".cs") for p in paths):
            raise ValueError(f"Bad list for {repo}")
        dest = output / name
        if local:
            src = local / folder
            files = {p: (src / (Path(p).name if folder.endswith("-flat") else p)).read_bytes() for p in paths}
        else:
            files = fetch(repo, commit, paths)
        digest = hashlib.sha256()
        for p in paths:
            digest.update(p.encode() + b"\0" + hashlib.sha256(files[p]).digest())
        if digest.hexdigest() != expected:
            raise ValueError(f"{repo} file names or contents differ from {commit}")
        if dest.exists():
            present = {f.relative_to(dest).as_posix() for f in dest.rglob("*") if f.is_file()}
            if present != set(files) or any((dest / p).read_bytes() != data for p, data in files.items()):
                raise ValueError(f"Different files already in {dest}. Choose a fresh directory.")
        else:
            for p, data in files.items():
                (dest / p).parent.mkdir(parents=True, exist_ok=True)
                (dest / p).write_bytes(data)
        print(f"{name}: {len(files)} files verified, {repo}@{commit}", flush=True)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("output", type=Path)
    cli.add_argument("--local", type=Path, help="Root of the offline workspace snapshot")
    args = cli.parse_args()
    prepare(args.output, args.local)
