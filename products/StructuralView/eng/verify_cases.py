"""利用場面ごとに、文書が案内するテストが実際に実行されたことを照合する。"""
from pathlib import Path
import re

MIN_CASES = 49
PACKAGE_CASE = 39


def index(root, document="docs/use-cases.md"):
    text = (root / document).read_text(encoding="utf-8")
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


def check_types(root, cases, exported):
    # Type.FullName は入れ子を +、型引数の数をバッククォートと個数で表す。
    def display(name):
        if not name.startswith("Immutive.StructuralView."):
            raise ValueError(f"公開型の名前空間が異なります。{name}")
        short = name.removeprefix("Immutive.StructuralView.").replace("+", ".")
        return re.sub(r"`(\d+)", lambda m: "<" + "," * (int(m[1]) - 1) + ">", short)

    names = [display(name) for name in exported]
    if not names or len(names) != len(set(names)):
        raise ValueError(f"公開型の一覧が空または重複しています。{names}")
    mapped = set()
    covered = set()
    phases = {"Definition", "Selection", "Evaluation", "Comparison", "Display", "Output"}
    text = (root / "docs/public-types.md").read_text(encoding="utf-8")
    for line in text.splitlines():
        if not line.startswith("| ") or line.startswith("| Operation "):
            continue
        phase, ids, listed = map(str.strip, line.strip("|").split("|"))
        references = {int(i) for i in ids.split(", ")}
        if phase not in phases or not references <= set(cases):
            raise ValueError(f"操作または利用場面を確認してください。{line}")
        for cell in listed.split(", "):
            name = cell.strip("`")
            if cell != f"`{name}`" or not name or name in mapped:
                raise ValueError(f"公開型の表記または重複を確認してください。{cell}")
            mapped.add(name)
        covered.update(references)
    if set(names) != mapped or set(cases) != covered:
        raise ValueError(f"公開型の未登録 {sorted(set(names) - mapped)} "
                         f"未検出 {sorted(mapped - set(names))} "
                         f"未対応の利用場面 {sorted(set(cases) - covered)}")
