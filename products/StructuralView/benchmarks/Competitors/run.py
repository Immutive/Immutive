"""競合比較を通常のソリューションや CI から独立して実行する。"""
import argparse
from collections import Counter
from datetime import datetime, timezone
from hashlib import sha256
import json
import os
from pathlib import Path
import platform
import subprocess
import tempfile
from xml.etree import ElementTree

from matrix import parse
from report import TARGETS, ORDERS, render

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
ENV = dict(os.environ, DOTNET_PROCESSOR_COUNT="2", DOTNET_TieredCompilation="0")


def capture(*cmd):
    return subprocess.check_output(cmd, cwd=ROOT, env=ENV, text=True, encoding="utf-8")


def revision():
    if capture("git", "status", "--porcelain"):
        raise ValueError("測定には変更のない作業ツリーを使ってください。実装中は --check で確認できます。")
    return capture("git", "rev-parse", "HEAD").strip()


def environment(commit):
    # リポジトリ外のパス、ホスト名、アカウントなどは記録しない。
    cpu = Path("/proc/cpuinfo")
    model = next((row.partition(":")[2].strip() for row in cpu.read_text().splitlines()
                  if row.startswith("model name")), "") if cpu.exists() else ""
    lock = (HERE / "packages.lock.json").read_bytes()
    packages = json.loads(lock)["dependencies"]
    versions = {tfm: {p: info["resolved"] for p, info in packages[tfm].items() if info["type"] == "Direct"}
                for tfm in TARGETS}
    if versions[TARGETS[0]] != versions[TARGETS[1]]:
        raise RuntimeError("対象ランタイムで比較するパッケージの版が異なります。")
    return dict(commit=commit, timestamp=datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
                version=ElementTree.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version"),
                sdk=capture("dotnet", "--version").strip(), system=platform.system(), kernel=platform.release(),
                cpu=model or platform.machine(), packages=versions[TARGETS[0]], lock_sha256=sha256(lock).hexdigest())


def execute(tfm, order):
    print(f"{tfm} {order}", flush=True)
    return capture("dotnet", "--roll-forward", "LatestPatch",
                   HERE / "bin/Release" / tfm / "Competitors.dll", "--" + order)


def measure(base, commit):
    base.mkdir(exist_ok=True, parents=True)
    scratch = ROOT / "artifacts/competitors"
    scratch.mkdir(exist_ok=True, parents=True)
    with tempfile.TemporaryDirectory(dir=scratch) as folder:
        work = Path(folder)
        info = environment(commit)
        name = info["timestamp"].replace(":", "") + "-" + commit[:12]
        logs = work / "raw"
        logs.mkdir()
        for tfm in TARGETS:
            for index, order in enumerate(ORDERS, 1):
                output = execute(tfm, order)
                parse(output, tfm)
                (logs / f"{tfm}-{index}.tsv").write_text(output, encoding="utf-8", newline="\n")
        if revision() != commit:
            raise RuntimeError("測定中にコミットが変わりました。")
        info["logs"] = {path.name: sha256(path.read_bytes()).hexdigest() for path in sorted(logs.iterdir())}
        (work / "run.json").write_text(json.dumps(info, indent=2) + "\n", encoding="utf-8", newline="\n")
        for filename, text in render(work).items():
            (work / filename).write_text(text, encoding="utf-8", newline="\n")
        dest = base / name
        if dest.exists():
            raise FileExistsError(dest)
        work.rename(dest)
        print(dest.relative_to(ROOT) / "README.md")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    args = parser.add_mutually_exclusive_group()
    args.add_argument("--check", action="store_true", help="計時せずに全条件を検査")
    args.add_argument("--record", action="store_true", help="検査済みの結果をリポジトリの results に追加")
    args.add_argument("--verify", type=Path, metavar="DIR", help="測定記録から表と集計を再検査")
    options = parser.parse_args()
    if options.verify:
        for name, expected in render(options.verify).items():
            if (options.verify / name).read_text(encoding="utf-8") != expected:
                raise ValueError(f"測定記録と {name} が一致しません。")
        print("測定記録と集計が一致しました。")
        return
    commit = None if options.check else revision()
    for command in (("restore", "--locked-mode"), ("build", "-c", "Release", "--no-restore")):
        subprocess.run(["dotnet", *command, HERE / "Competitors.csproj", "-warnaserror"],
                       env=ENV, cwd=ROOT, check=True)
    if options.check:
        for target in TARGETS:
            runtime, rows, features = parse(execute(target, "check"), target, check=True)
            print(runtime, len(features), "検査", dict(Counter(s.status for s in rows.values())))
    else:
        measure(HERE / "results" if options.record else ROOT / "artifacts/competitors", commit)


if __name__ == "__main__":
    main()
