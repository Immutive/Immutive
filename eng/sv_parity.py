"""Run the upstream StructuralView consumer tests against a monorepo candidate."""
import argparse
from contextlib import contextmanager
from pathlib import Path
import json
import os
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
SV = Path("products/StructuralView")
REPO = "https://github.com/Immutive/Immutive"
OLD = "https://github.com/Immutive/StructuralView"
# Change checkout-dependent paths in disposable copies of the verification scripts.
# Keep all the checks on IDs, bytes, commit, source coverage and dependency metadata.
RULES = {
    "verify_distribution.py": [
        (f'REPOSITORY = "{OLD}"', f'REPOSITORY = "{REPO}"', 1),
        ('template.replace("/main/", "/" + commit + "/").strip()',
         'template.replace("/main/", "/" + commit + "/").replace('
         '"/Immutive/StructuralView/blob/" + commit + "/", '
         '"/Immutive/Immutive/blob/" + commit + "/products/StructuralView/").replace('
         '"/Immutive/StructuralView/tree/" + commit + "/", '
         '"/Immutive/Immutive/tree/" + commit + "/products/StructuralView/").strip()', 1)],
    "verify_source_link.py": [
        # Running git archive in this subdirectory loses its .gitattributes
        # context. Windows Git would convert LF blobs to CRLF before hashing.
        ('["git", "archive", "--format=tar"', '["git", "-c", "core.autocrlf=false", "archive", "--format=tar"', 1),
        ("raw.githubusercontent.com/Immutive/StructuralView/", "raw.githubusercontent.com/Immutive/Immutive/", 1),
        ('removeprefix("/_/")', 'removeprefix("/_/products/StructuralView/")', 2),
        ('"/_/src/"', '"/_/products/StructuralView/src/"', 1),
        ('"/_/{project}obj/Release/"', '"/_/products/StructuralView/{project}obj/Release/"', 1)],
    "verify_usage.py": [
        (OLD + "/blob/{commit}/", REPO + "/blob/{commit}/products/StructuralView/", 1)],
    "package_set.py": [
        ('*paths, *isolated, "-warnaserror"', f'*paths, *isolated, "-p:RepositoryUrl={REPO}", "-warnaserror"', 1)],
}


def adapt(name, body):
    for old, new, count in RULES[name]:
        if body.count(old) != count:
            raise ValueError(f"Review the monorepo adapter for {name}: {old}")
        body = body.replace(old, new)
    compile(body, name, "exec")
    return body


def run(root, *command):
    print("+", *command, flush=True)
    subprocess.run(command, cwd=root, check=True)


@contextmanager
def checkout(path):
    run(ROOT, "git", "worktree", "add", "--quiet", "--detach", path, "HEAD")
    try:
        for name in RULES:
            script = path / SV / "eng" / name
            if not script.is_file() or script.is_symlink() or not script.resolve().is_relative_to(path.resolve()):
                raise ValueError(f"Unexpected validator location {script}")
            script.write_text(adapt(name, script.read_text(encoding="utf-8")), encoding="utf-8")
        yield path / SV
    finally:
        # Only unregister the worktree created for this run.
        run(ROOT, "git", "worktree", "remove", "--force", path)


def pack(source, feed):
    run(source, "dotnet", "pack", "src/StructuralView", "-c", "Release", "-warnaserror",
        "-p:RepositoryUrl=" + REPO, "-o", feed)
    package, = feed.glob("*.nupkg")
    run(source, sys.executable, "-c", "import sys; sys.path.insert(0,'eng'); from pathlib import Path; "
        "from verify_distribution import verify_distribution; "
        "verify_distribution(Path(sys.argv[1]), Path.cwd())", package)
    return package


def execute(suite):
    if suite == "site":
        source = ROOT / SV
        base = json.loads((ROOT / "eng/provenance.json").read_bytes())["imports"]["StructuralView"]["head"]
        run(source, sys.executable, "eng/dev.py", "check", "blazor")
        # Old coverage and API readers resolve absolute paths against the product directory.
        env = dict(os.environ, DeterministicSourcePaths="false")
        subprocess.run([sys.executable, "eng/dev.py", "check", "site", "--base", base],
                       env=env, cwd=source, check=True)
        return
    with TemporaryDirectory() as folder:
        tmp = Path(folder)
        with checkout(tmp / "a") as source:
            if suite == "desktop":
                if os.name != "nt":
                    raise ValueError("Desktop checks require Windows")
                run(source, sys.executable, "eng/verify_desktop.py", "--clipboard")
                run(source, "dotnet", "run", "-c", "Release", "--project", "website/ui/Desktop",
                    "--", "--capture", ROOT / "artifacts/screens")
            elif suite == "editing":
                run(source, sys.executable, "eng/verify_editing.py", "--measure")
            else:
                package = pack(source, tmp / "first")
                if suite == "rebuild":
                    with checkout(tmp / "b") as other:
                        second = pack(other, tmp / "second")
                        run(source, sys.executable, "-c", "import sys; sys.path.insert(0,'eng'); "
                            "from check_rebuild import compare; compare(*sys.argv[1:])", package, second)
                    run(source, sys.executable, "eng/first-use/score.py", package)
                    run(source, sys.executable, "eng/paired/run.py", package, "--quick")
                elif suite in ("managed", "native"):
                    run(source, sys.executable, "-c", "import sys; sys.path.insert(0,'eng'); "
                        "from verify import consume; consume(sys.argv[1]=='native', package=sys.argv[2])",
                        suite, package)
                else:
                    raise ValueError(suite)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("suite", choices=["site", "desktop", "editing", "rebuild", "managed", "native"])
    execute(cli.parse_args().suite)
