"""Run a bounded, reproducible Stryker.NET audit. Treat missed controls as failures."""
from collections import Counter
from pathlib import Path
import json
import subprocess
import time


HERE = Path(__file__).resolve().parent
PRODUCT = HERE.parents[1] / "src/StructuralView"
RUNTIME = "Engine/Runtime/"
# Offsets are recomputed each run. Moving a method must never disable its test silently.
SPANS = [
    ("StructureTree.cs", "public StructureComparison CompareTrees(", "if (PreparedSelection"),
    (RUNTIME + "KeyedIndex.cs", "if(old<0)continue;", "int[] removed="),
    (RUNTIME + "InspectionComparison.cs", "if (before is null)", "if (before is not StructureNode.Group"),
    (RUNTIME + "Comparison.cs", "if (nested.Children.Count == 0)", "foreach (var change in child."),
    (RUNTIME + "ProjectionEngine.cs", "coverage.Visible |= position", "coverage.BeforeRows = null;"),
]


def scopes():
    for name, start, stop in SPANS:
        text = (PRODUCT / name).read_bytes().decode("utf-8-sig")
        first = text.index(start)
        last = text.index(stop, first + len(start))

        def offset(i):
            return len(text[:i].encode("utf-16-le")) // 2

        yield (Path(name).name, f"**/{Path(name).name}{{{offset(first)}..{offset(last)}}}",
               range(text.count("\n", 0, first) + 1, text.count("\n", 0, last) + 1))


def audit(tool, out):
    config = {"stryker-config": {
        "project": "StructuralView.csproj", "configuration": "Release",
        "target-framework": "net10.0", "test-runner": "vstest",
        "mutation-level": "Standard", "coverage-analysis": "off",
        "concurrency": 1, "mutate": [pattern for _, pattern, _ in scopes()], "additional-timeout": 20000,
        "reporters": ["json", "html", "cleartext"],
    }}
    path = out / "scope.json"
    path.write_text(json.dumps(config, indent=2), encoding="utf-8")
    start = time.monotonic()
    with (out / "stryker.log").open("w", encoding="utf-8") as log:
        subprocess.run([tool, "--output", out / "stryker", "--config-file", path, "--test-case-filter", "FullyQualifiedName~MutationChecks"],
                       cwd=HERE, stdout=log, stderr=subprocess.STDOUT, check=True, timeout=1500)
    report, = (out / "stryker").rglob("mutation-report.json")
    results = json.loads(report.read_text(encoding="utf-8-sig"))
    summarize(results["files"], out, time.monotonic() - start)


def summarize(files, out, elapsed):
    counts = Counter()
    rows = []
    seen = set()
    controls = {}
    ranges = {name: lines for name, _, lines in scopes()}
    target_files = set(ranges)
    tested = set()
    for file, data in files.items():
        for hit in data["mutants"]:
            status = hit["status"]
            if status == "Ignored":
                continue
            loc = hit["location"]["start"]
            line, column = loc["line"], loc["column"]
            name, operator, replacement = Path(file).name, hit["mutatorName"], hit["replacement"]
            # The JSON also includes compiler failures outside the selected spans.
            if status == "CompileError" and line not in ranges.get(name, ()):
                continue
            identity = (file, json.dumps(hit["location"], sort_keys=True), operator, replacement)
            if identity in seen:
                raise RuntimeError(f"重複した変異 {identity}")
            seen.add(identity)
            counts[status] += 1
            if status in ("Killed", "Survived"):
                tested.add(name)
            if name == "ProjectionEngine.cs" and operator.endswith("to ExclusiveOrAssignmentExpression mutation"):
                controls["second inversion"] = status
            if name == "InspectionComparison.cs" and operator == "Boolean mutation" and replacement == "true":
                controls[("boundary", line)] = status
            if name == "StructureTree.cs" and operator == "Statement mutation" and replacement == ";":
                controls[line] = status
            if status != "Killed":
                value = replacement.replace("|", r"\|").replace("\n", " ")
                rows.append(f"| {status} | {name} | {line}, {column} | {operator} {value} |")
    summary = ["# 変異テスト", "", f"経過 {elapsed:.1f} 秒", "", str(dict(counts)), "",
               "| 判定 | 対象 | 行、列 | 変異 |", "|---|---|---|---|", *rows]
    text = "\n".join(summary) + "\n"
    print(text)
    (out / "summary.md").write_text(text, encoding="utf-8")
    if target_files - tested:
        raise RuntimeError(f"実行済みの変異がない対象 {sorted(target_files - tested)}")
    if controls.get("second inversion") != "Killed":
        raise RuntimeError(f"2 回の逆転が打ち消し合う変異を検出できません {controls}")
    source = (PRODUCT / "StructureTree.cs").read_text(encoding="utf-8")
    for argument in ("before", "after"):
        check = f"ArgumentNullException.ThrowIfNull({argument});"
        line = source.count("\n", 0, source.index(check, source.index(SPANS[0][1]))) + 1
        if controls.get(line) != "Killed":
            raise RuntimeError(f"対照に使う {argument} の検査の削除を検出できません {controls}")
    comparison = (PRODUCT / RUNTIME / "InspectionComparison.cs").read_text(encoding="utf-8")
    for kind in ("Added", "Removed"):
        check = f"return new(false, new Change.{kind}("
        line = comparison.count("\n", 0, comparison.index(check)) + 1
        if controls.get(("boundary", line)) != "Killed":
            raise RuntimeError(f"{kind} をグループの置換と誤認する変異を検出できません {controls}")
