"""Seed a real visibility error in an isolated copy and check the precise failures."""
import os
from pathlib import Path
import re
import shutil
import subprocess
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
PATH = Path("src/StructuralView/Engine/Runtime/ProjectionEngine.cs")
CORRECT = "coverage.Hidden = count != change.BeforeOrder.Length;"
INCORRECT = "coverage.Hidden = count != before.Count;"


def verify_failures(report):
    outcomes = {}
    for case in ET.parse(report).findall(".//{*}UnitTestResult"):
        match = re.search(r"left: (\d+), right: (\d+)", case.attrib["testName"])
        if not match:
            raise ValueError(case.attrib["testName"])
        pair = tuple(map(int, match.groups()))
        if pair in outcomes:
            raise ValueError(f"重複した表示条件 {pair}")
        outcomes[pair] = case.attrib["outcome"]
    expected = {(7, 7): "Passed", (7, 6): "Passed", (5, 7): "Passed", (0, 0): "Passed",
                (6, 7): "Failed", (6, 6): "Failed"}
    if outcomes != expected:
        raise RuntimeError(f"既知の表示判定の誤りと検出結果が一致しません {outcomes}")


def probe(tmp, out, targets):
    root = tmp / "control"
    for folder in ("src", "eng/qa"):
        shutil.copytree(ROOT / folder, root / folder,
                        ignore=shutil.ignore_patterns("bin", "obj", "__pycache__", "TestResults", "StrykerOutput"))
    for name in ("global.json", "Directory.Build.props"):
        shutil.copyfile(ROOT / name, root / name)
    source = root / PATH
    original = source.read_text(encoding="utf-8")
    if original.count(CORRECT) != 1:
        raise ValueError(f"検査対象が一意に決まりません {PATH}")
    source.write_text(original.replace(CORRECT, INCORRECT), encoding="utf-8")

    # Never share the output binaries with the unmodified reference build.
    for target in targets:
        result = out / "sensitivity" / target
        (result / "session").mkdir(parents=True)
        env = dict(os.environ, VSTEST_ARTIFACTS_DIRECTORY=str(result / "session"))
        env.pop("ArtifactsPath", None)
        env.pop("UseArtifactsOutput", None)
        args = ["dotnet", "test", "eng/qa/Checks.csproj", "-c", "Release", "-f", target, "-warnaserror",
                "--filter", "FullyQualifiedName~MutationChecks.ReorderRequiresTwoInvertedKeysVisibleOnBothSides",
                "--logger", "trx;LogFileName=control.trx", "--results-directory", result]
        log = result / "control.log"
        with log.open("w", encoding="utf-8") as output:
            run = subprocess.run(args, cwd=root, env=env, stdout=output, stderr=subprocess.STDOUT)
        if run.returncode != 1:
            raise RuntimeError(f"表示判定の誤りに対する終了コードが異なります {run.returncode} {log}")
        # A build error or an unrelated test failure does not count as detection.
        verify_failures(result / "control.trx")
        print(f"{target} 変更前の A を隠した 2 条件だけで誤りを検出しました。")
