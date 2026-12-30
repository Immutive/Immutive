"""Build an isolated, local-only .NET 10 evaluation kit from the #515 product checkout."""
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

here = Path(__file__).resolve().parent
repo = Path(sys.argv[1]).resolve(strict=True)
commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=repo, text=True).strip()
sv = repo / "products/StructuralView"
out = Path(sys.argv[2]).resolve()
out.mkdir()
feed = out / "feed"
feed.mkdir()
shutil.copy2(here / "NuGet.Config", out)
shutil.copytree(here / "Rows", out / "Rows", ignore=shutil.ignore_patterns("bin", "obj"))
with tempfile.TemporaryDirectory() as folder:
    root = Path(folder)
    shutil.copytree(sv / "src", root / "src", ignore=shutil.ignore_patterns("bin", "obj", "artifacts"))
    shutil.copy2(sv / "LICENSE", root)
    text = (sv / "Directory.Build.props").read_text(encoding="utf-8")
    for tag, old, new in [("Version", "1.1.0", "1.2.0-local.513.2"),
                          ("InvariantsVersion", "1.0.0", "1.0.1-local.513.2")]:
        key = f"<{tag}>{old}</{tag}>"
        if text.count(key) != 1:
            raise ValueError(f"Review version for {commit}")
        text = text.replace(key, f"<{tag}>{new}</{tag}>")
    (root / "Directory.Build.props").write_text(text, encoding="utf-8")
    subprocess.run(["dotnet", "build", "src/StructuralView.Editing", "-c", "Release",
                    "-m:1", "-p:UseSharedCompilation=false"], cwd=root, check=True)
    for name in ("StructuralView", "Immutive.Invariants", "StructuralView.Validation", "StructuralView.Editing"):
        subprocess.run(["dotnet", "pack", "src/" + name, "-c", "Release", "--no-build",
                        "-o", feed, "-m:1", "-p:RepositoryCommit=" + commit], cwd=root, check=True)
