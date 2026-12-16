"""利用場面ごとに、文書が案内するテストが実際に実行されたことを照合する。"""
from pathlib import Path
import re

MIN_CASES = 41
PACKAGE_CASE = 39


def index(root):
    text = (root / "docs/use-cases.md").read_text(encoding="utf-8")
    cases = {}
    for line in text.splitlines():
        if not re.match(r"\|\s*\d", line):
            continue
        number, scenario, expectation, link = map(str.strip, line.strip("|").split("|"))
        case = int(number)
        match = re.fullmatch(r"\[[^\]]+\]\(\.\./((?:tests/[\w.]+/[\w.]+\.cs|eng/verify_usage\.py))\)", link)
        if not scenario or not expectation or not match or case in cases:
            raise ValueError(f"利用場面の記述または重複を確認してください。{line}")
        source = root / match[1]
        if not source.is_file() or (case == PACKAGE_CASE) != (source.name == "verify_usage.py"):
            raise ValueError(f"{number} の実行例を確認してください。{source}")
        cases[case] = source
    if sorted(cases) != list(range(1, max(MIN_CASES, len(cases)) + 1)):
        raise ValueError(f"利用場面の番号に抜けがあります。{sorted(cases)}")
    return cases


def check_report(cases, project, target, report):
    expected = {(number, source.name) for number, source in cases.items() if source.parent == project}
    seen = set()
    if report.is_file():
        for line in report.read_text(encoding="utf-8").splitlines():
            number, file = line.split("\t")
            seen.add((int(number), file))
    if expected != seen:
        raise RuntimeError(f"{project.name} {target} 利用場面の未実行 {sorted(expected - seen)} "
                           f"未登録 {sorted(seen - expected)}")
    return {number for number, _ in seen}
