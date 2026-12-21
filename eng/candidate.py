"""Check one unpublished package set on Linux, Windows and the bilingual website."""
from hashlib import sha256
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from package_set import DEPENDENCIES, NAME, check_member, pack_set, release_digest, ui_config, verify_hashes

VERSION = "1.0.0"


def manifest(commit, digest, hashes):
    lines = "".join(f"{checksum}  {file}\n" for file, checksum in hashes.items())
    return f"Unpublished {VERSION} · {commit}\n\nSHA-256 {digest}\n\n```text\n{lines}```"


def inspect_feed(feed, digest, commit):
    # Check the entire set before opening any archive or running a restore.
    files = {name: f"{name}.{VERSION}.nupkg" for name in DEPENDENCIES}
    if {p.name for p in feed.iterdir()} != set(files.values()):
        raise ValueError("候補版の配布フォルダーの構成が一致しません。")
    hashes = {file: sha256((feed / file).read_bytes()).hexdigest() for file in files.values()}
    if release_digest(hashes) != digest:
        raise ValueError("候補版の SHA-256 が一致しません。")
    for name, file in files.items():
        with ZipFile(feed / file) as archive:
            check_member(archive, name, VERSION, commit)
    return hashes


def pack(root, feed, commit):
    feed.mkdir(parents=True, exist_ok=False)
    _, hashes = pack_set(root, feed, candidate_version=VERSION)
    digest = release_digest(hashes)
    inspect_feed(feed, digest, commit)
    summary = manifest(commit, digest, hashes)
    print(summary, flush=True)
    if path := os.getenv("GITHUB_STEP_SUMMARY"):
        with open(path, "a", encoding="utf-8") as output:
            print(summary, file=output)
    if path := os.getenv("GITHUB_OUTPUT"):
        with open(path, "a", encoding="utf-8") as output:
            print(f"digest={digest}", file=output)


def apps(root, feed):
    from verify import consume, run
    from verify_editing import verify
    from verify_guides import verify_guides
    from verify_sdk10 import verify_sdk10
    from verify_usage import check_links

    if not sys.platform.startswith("linux"):
        raise ValueError("Native AOT の利用例には Linux x64 が必要です。")
    package = feed / f"{NAME}.{VERSION}.nupkg"
    check_links(package, root)
    with TemporaryDirectory() as tmp:
        client = Path(tmp)
        shutil.copytree(feed, client / "feed")
        ui_config(client)
        shutil.copy(root / "global.json", client)
        shutil.copytree(root / "tests/OrderExample", client / "tests/OrderExample",
                        ignore=shutil.ignore_patterns("bin", "obj"))
        verify_sdk10(client, VERSION, run, root / "eng/sdk10")
        args = ["-c", "Release", "-warnaserror", f"-p:ConsumerVersion={VERSION}",
                f"-p:RestorePackagesPath={client / 'packages'}"]
        verify_guides(client, root, run, args, VERSION)
    verify(feed, VERSION, "--measure")
    consume(True, package=package, source=root)
    run(sys.executable, "eng/first-use/score.py", package, cwd=root)
    run(sys.executable, "eng/paired/run.py", package, cwd=root)


def website(root, feed, hashes, commit):
    # Build the release variant, including its downloadable console and WASM projects.
    # Isolate both restore sources and cached packages even when 1.0.0 already exists.
    with TemporaryDirectory() as tmp:
        client = Path(tmp)
        shutil.copytree(feed, client / "feed")
        cache = client / "packages"
        env = dict(os.environ, RestoreConfigFile=str(ui_config(client, website=True)), NUGET_PACKAGES=str(cache))
        site = client / "site"
        subprocess.run([sys.executable, "website/build.py", "--version", VERSION, "--sha", commit,
                        "--output", site, "--packages", *DEPENDENCIES], cwd=root, env=env, check=True)
        for name in DEPENDENCIES:
            file = f"{name}.{VERSION}.nupkg"
            restored = cache / name.lower() / VERSION / file.lower()
            if not restored.is_file() or sha256(restored.read_bytes()).hexdigest() != hashes[file]:
                raise ValueError(f"公式サイトが使用したパッケージが候補版と一致しません。{name}")
        for script in ("check", "browser_test"):
            subprocess.run([sys.executable, f"website/{script}.py", "--site", site], cwd=root, env=env, check=True)


def check(root, stage, feed, digest):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip()
    if stage == "pack":
        pack(root, feed, commit)
        return
    hashes = inspect_feed(feed, digest, commit)
    if stage == "apps":
        apps(root, feed)
    elif stage == "desktop":
        if os.name != "nt":
            raise ValueError("WinForms・WPF とクリップボードの検査には Windows が必要です。")
        from verify_desktop import verify
        app = root / "artifacts/candidate-desktop"
        verify(feed, VERSION, clipboard=True, publish=app)
        shutil.copy(root / "LICENSE", app / "LICENSE-StructuralView.txt")
        (app / "BUILD.txt").write_text(manifest(commit, digest, hashes), encoding="utf-8", newline="\n")
    elif stage == "website":
        website(root, feed, hashes, commit)
    else:
        raise ValueError(f"Unknown candidate stage {stage}")
    verify_hashes(feed, hashes)
    print(f"{stage} passed · unpublished {VERSION} · {commit} · SHA-256 {digest}")
