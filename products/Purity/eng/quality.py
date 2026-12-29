"""Measure a local Purity candidate. No upload, stable attestation or release operation."""
import argparse
from hashlib import sha256
from html import escape
import json
import os
from pathlib import Path
import re
import shutil
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile

import ci
import value_collections

ROOT = ci.ROOT
sys.path.insert(0, str(ROOT.parents[1]))
from assurance import inventory, report
from assurance.v1 import report as common
from design import brand

require = common.require


def run(*args, log=None):
    if log is None:
        subprocess.run(args, cwd=ROOT, check=True)
        return
    with log.open("wb") as stream:
        subprocess.run(args, cwd=ROOT, check=True, stdout=stream, stderr=subprocess.STDOUT)
    return log.read_text(encoding="utf-8")


def field(output):
    # Select before examining the diagnostic. Unknown and effectful bodies both stay
    # in the denominator. Count each method once, including any injected failures.
    rows = re.findall(r" eligible=(\d+) clean=(\d+) effect=(\d+) risk=(\d+) unknown=(\d+)$", output, re.M)
    require(len(rows) == 7, "Missing checkout or sample projects")
    counts = [sum(map(int, column)) for column in zip(*rows)]
    total, clean, effect, risk, unknown = counts
    require(total > 0 and total == sum(counts[1:]) and
            output.rstrip().endswith(f"PASS Field checked {total} injected clock reads"), "Incomplete field run")
    return dict(total=total, clean=clean, effect=effect, risk=risk, unknown=unknown, verified=clean + risk)


def contracts(package, out, collector):
    for _, framework in ci.TARGETS:
        run("dotnet", "build", "tests/Contracts", "-f", framework, "-c", "Release", "-m:1")
        with TemporaryDirectory() as directory, ZipFile(package) as archive:
            folder = Path(directory) / framework
            shutil.copytree(ROOT / "tests/Contracts/bin/Release" / framework, folder)
            for name in (ci.ANALYZER, ci.CODE_FIX):
                # Run contracts against the packaged modules even if the local build
                # was made with different path mapping or a different SDK patch.
                (folder / Path(name).name).write_bytes(archive.read(name))
            command = ["dotnet", folder / "Contracts.dll"]
            if framework == "net10.0":
                command = [collector, "collect", "--nologo", "-t", "20000", "-f", "cobertura",
                           "-o", out / "coverage.xml", "-s", ROOT / "eng/coverage.xml", *command]
            log = run(*command, log=out / (framework + ".log"))
            require("PASS Purity analyzer contracts" in log and "PASS Purity cancellation and retry" in log,
                    f"Incomplete {framework} tests")
    root = ET.parse(out / "coverage.xml").getroot()
    modules = root.findall("./packages/package")
    require(sorted(m.get("name") for m in modules) == [ci.PACKAGE + suffix for suffix in (".Analyzers", ".CodeFixes")]
            and all(m.find("./classes/class") is not None and float(m.get("line-rate")) > 0 for m in modules),
            "Missing analyzer or code fix coverage")
    def count(key):
        return [int(root.attrib[key + "-" + k]) for k in ("covered", "valid")]
    return dict(component="Analyzer + generator + code fix (.NET 10)", lines=count("lines"), branches=count("branches"))


def measure(package, out, collector, pairs):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    run("git", "diff", "--exit-code", "--quiet", commit, "--", ".")
    digest = sha256(package.read_bytes()).hexdigest()
    assets = inventory.contents(ci.PACKAGE, package)
    examples = ci.inspect_package(package)
    run("dotnet", "run", "--project", "tests/PackageProof", "-c", "Release", "--", package, commit)
    with TemporaryDirectory() as directory:
        for sdk, framework in ci.TARGETS:
            ci.check_delivery(package, Path(directory), sdk, framework, examples)
    value_collections.verify(package)
    coverage = contracts(package, out, collector)
    result = field(run("dotnet", "run", "--project", "tests/Field", "-c", "Release", "--",
                       "--package", package, log=out / "field.log"))
    run(sys.executable, "-B", "eng/performance.py", "--package", package, "--out", out / "performance.json",
        "--pairs", str(pairs))
    perf = json.loads((out / "performance.json").read_bytes())
    require(digest == perf["package_sha256"] == sha256(package.read_bytes()).hexdigest()
            and commit == perf["commit"] and [w["callers"] for w in perf["workloads"]] == [8, 128],
            "Measurement identity or workload mismatch")
    run("git", "diff", "--exit-code", "--quiet", commit, "--", ".")
    data = dict(package=ci.PACKAGE, version=ci.VERSION, package_sha256=digest, commit=commit,
                package_bytes=assets["bytes"], inventory=assets, field=result, coverage=[coverage],
                environment=dict(os=perf["os"], sdk=subprocess.check_output(["dotnet", "--version"], cwd=ROOT,
                                 text=True).strip(), target="net10.0 / net11.0"), checks=[], metrics=[], limitations=[])
    for name, evidence in (
            ("source-link", "PackageProof / embedded PDB / both DLLs"),
            ("consumer", "DeliveryRules + ValueCollections / .NET 10, 11"),
            ("tests", "net10.0.log + net11.0.log / package DLLs"),
            ("clock", f"field.log / {result['total']} injected reads at exact source locations")):
        data["checks"].append(dict(id=name, status="pass", evidence=evidence))
    for w in perf["workloads"]:
        suffix = "" if w["callers"] == 128 else "_8"
        edits = w["roslyn"]["edits"]
        artifacts = w["artifacts"]["package"]
        for name, value, unit in (
                ("generated_source", artifacts["generated_source_bytes"], "B"),
                ("consumer_dll", artifacts["dll_bytes"], "B"), ("consumer_il", artifacts["il_bytes"], "B"),
                ("paired_build_ratio", w["summary"]["elapsed_ns"]["paired_ratio"]["median"], "x"),
                ("document_median", median(e["document_ms"] for e in edits), "ms"),
                ("document_allocation_median", median(e["document_allocated_bytes"] for e in edits), "B")):
            data["metrics"].append(dict(name=name + suffix, value=round(value, 5), unit=unit))
    data["targets"] = dict(field_95=result["verified"] * 100 >= result["total"] * 95,
                           build_10=all(w["within_10_percent"] for w in perf["workloads"]))
    data["limitations"] = [
        f"選定した静的な計算で副作用を検証できたのは {result['verified']}/{result['total']} 件。"
        f"診断なし {result['clean']}、例外の可能性 {result['risk']}、副作用 {result['effect']}、未確認 {result['unknown']}。",
        "実装4製品と業務例3件を再コンパイル。対象を限定しており、全メソッドの適用率や誤診断率は示しません。",
        f"SDK {perf['sdk']} で復元後に交互に {pairs} 組を再ビルド。末尾 _8 は8呼び出し、他は128呼び出し。"
        "時間比は各組の導入後÷導入前の中央値。詳細は performance.json を参照。",
        "文書編集の割当はプロセス全体。実際の IDE での操作時間、実行中の取消応答、一般のプロジェクトでの上限は未確認。"]
    common.check_results(data)
    return data


def write(data, out):
    targets = [label + ("達成" if data["targets"][key] else "未達")
               for key, label in (("field_95", "選定例の検証率95%以上　"), ("build_10", "ビルド時間の増加10%以内　"))]
    markdown = common.render(data) + "\n## 開発目標の判定\n\n" + "".join("- " + s + "\n" for s in targets)
    (out / "quality.json").write_bytes(report.encode(data))
    (out / "quality.md").write_text(markdown, encoding="utf-8")
    lines = [*targets, *data["limitations"]]
    body = "<h2>開発目標と測定条件</h2>" + "".join("<p>" + escape(line) + "</p>" for line in lines)
    body += '<h2>検証記録</h2><ul>' + "".join(
        f'<li><a href="{path}">{label}</a></li>' for path, label in (
            ("quality.md", "カバレッジと実測値"), ("quality.json", "パッケージの照合情報"),
            ("field.log", "製品・業務例ごとの診断"), ("performance.json", "実行順と個別計測"))) + "</ul>"
    (out / "index.html").write_bytes(report.html(ci.PACKAGE + " " + ci.VERSION, body,
                                                 brand.stylesheet() + brand.css("reports.css")))
    print(*targets, sep="\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--collector", default="dotnet-coverage")
    parser.add_argument("--pairs", type=int, default=4)
    args = parser.parse_args()
    if not sys.platform.startswith("linux") or args.pairs < 2 or args.pairs % 2:
        parser.error("Use Linux with an even number of pairs of at least 2")
    os.environ["DOTNET_CLI_UI_LANGUAGE"] = "en-US"
    output = args.out.resolve()
    output.mkdir(parents=True, exist_ok=False)
    write(measure(args.package.resolve(), output, args.collector, args.pairs), output)
