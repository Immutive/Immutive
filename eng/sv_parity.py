"""Run the StructuralView consumer tests against a monorepo candidate."""
import argparse
from contextlib import contextmanager
from pathlib import Path
import os
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
SV = Path("products/StructuralView")
REPO = "https://github.com/Immutive/Immutive"


def run(root, *command):
    print("+", *command, flush=True)
    subprocess.run(command, cwd=root, check=True)


@contextmanager
def checkout(path):
    run(ROOT, "git", "worktree", "add", "--quiet", "--detach", path, "HEAD")
    try:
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
    if suite == "blazor":
        run(ROOT / SV, sys.executable, "eng/dev.py", "check", "blazor")
        return
    if suite == "components":
        # Coverage paths for consumer examples are relative to the product checkout.
        subprocess.run([sys.executable, "site/build.py", "--components"], cwd=ROOT / SV,
                       env=dict(os.environ, DeterministicSourcePaths="false"), check=True)
        run(ROOT / SV, sys.executable, "site/smoke.py", "--components")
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
    cli.add_argument("suite", choices=["blazor", "components", "desktop", "editing", "rebuild", "managed", "native"])
    execute(cli.parse_args().suite)
