"""同一の製品ツリーを単独 Git とモノレポに配置し、同じホストで差を測る。"""
import json
from pathlib import Path
import statistics
import subprocess
import sys
from tempfile import TemporaryDirectory
import time

ROOT = Path(__file__).resolve().parents[1]
# 比較する利用側プロジェクトと、変更を加える実装ファイル。
CASES = {
    "StructuralView": ("tests/InvariantsEditingContracts/InvariantsEditingContracts.csproj",
                       "src/Immutive.Invariants/Invariants.cs"),
    "ValueCollections": ("tests/Immutive.ValueCollections.Tests/Immutive.ValueCollections.Tests.csproj",
                         "src/Immutive.ValueCollections/ValueArray.cs"),
    "Immutability": ("eng/poc-imm/Probe.csproj", "eng/poc-imm/Analyzer/SnapshotAnalyzer.cs"),
}


def run(root, *args, quiet=False):
    p = subprocess.run(args, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if p.returncode or not quiet:
        print(p.stdout.rstrip(), flush=True)
    p.check_returncode()
    return p.stdout.strip()


def git(root, *args):
    return run(root, "git", *args, quiet=True)


def isolated(name, work):
    # 比較用コミットは一時領域だけに作り、製品ディレクトリの Git tree ID を照合する。
    tree = git(ROOT, "rev-parse", "HEAD:products/" + name)
    run(ROOT, "git", "clone", "--no-checkout", "--local", "--quiet", str(ROOT), str(work))
    commit = git(work, "-c", "user.name=Test", "-c", "user.email=test@example.invalid",
                 "commit-tree", tree, "-m", "Product-only comparison")
    git(work, "remote", "set-url", "origin", "https://github.com/Immutive/" + name + ".git")
    git(work, "checkout", "--quiet", "--detach", commit)
    assert git(work, "rev-parse", "HEAD^{tree}") == tree
    print("INPUT", name, tree, flush=True)


def checks(name, root):
    if name == "ValueCollections":
        run(root, "dotnet", "test", CASES[name][0], "-c", "Release", "--no-build", "--no-restore")
    else:
        for project in (["eng/poc-imm"] if name == "Immutability" else
                        ["tests/InvariantsContracts", "tests/InvariantsEditingContracts"]):
            for fw in ("net10.0", "net11.0"):
                run(root, "dotnet", "run", "--project", project, "-c", "Release", "-f", fw)


def compare(name):
    project, edited = CASES[name]
    with TemporaryDirectory() as directory:
        roots = {"split": Path(directory) / name, "mono": ROOT / "products" / name}
        isolated(name, roots["split"])
        build = ["dotnet", "build", project, "-c", "Release", "-f", "net10.0", "--no-restore", "-v:q"]
        for layout, root in roots.items():
            print("WARMUP", layout, flush=True)
            run(root, "dotnet", "--version")
            run(root, "dotnet", "restore", project)
            run(root, *build)
        before = (roots["split"] / edited).read_bytes()
        assert (roots["mono"] / edited).read_bytes() == before
        results = []
        try:
            for n in range(4):
                order = list(roots) if n % 2 == 0 else list(reversed(roots))
                for layout in order:
                    root = roots[layout]
                    for mode in ("edit", "noop"):
                        if mode == "edit":
                            (root / edited).write_bytes(before + f"\n// Layout trial {n}\n".encode())
                        start = time.perf_counter()
                        run(root, *build, quiet=True)
                        seconds = round(time.perf_counter() - start, 4)
                        results.append([n, layout, mode, seconds])
                        print("SAMPLE", name, n, layout, mode, seconds, flush=True)
        finally:
            for root in roots.values():
                (root / edited).write_bytes(before)
        print("RESULT", json.dumps({"project": name, "samples": results}), flush=True)
        for mode in ("edit", "noop"):
            pairs = {key: [s for _, k, m, s in results if k == key and m == mode] for key in roots}
            print("MEDIAN", mode, {k: statistics.median(v) for k, v in pairs.items()})
        for layout, root in roots.items():
            print("TEST", layout, flush=True)
            run(root, *build, quiet=True)
            checks(name, root)
            git(root, "diff", "--exit-code")
        print("PASS BOTH", name)


if __name__ == "__main__":
    compare(sys.argv[1])
