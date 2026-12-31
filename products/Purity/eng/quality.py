"""Measure a local Purity candidate. No upload, stable attestation or release operation."""
import argparse
from collections import Counter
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


def cohorts(output, counts):
    # This list is also checked for the baseline. No diagnostic selects a group.
    expected = (ROOT / "tests/Field/cohorts.txt").read_text(encoding="utf-8").splitlines()
    rows = [line.removeprefix("Scope ").rsplit(" ", 1) for line in output.splitlines()
            if line.startswith("Scope ")]
    require(len(expected) == len(set(expected)) == 17 and sorted(key for key, _ in rows) == sorted(expected),
            "Review changed field signatures or direct dependencies")
    groups = {"local": Counter(), "external": Counter()}
    for key, outcome in rows:
        groups["local" if key.endswith(" local") else "external"][outcome] += 1
    result = {}
    for group, size in (("local", 16), ("external", 1)):
        ids = groups[group]
        require(sum(ids.values()) == size and ids.keys() <= {"clean", "PURE001", "PURE002", "PURE003"},
                f"Unexpected {group} result")
        result[group] = dict(total=size, clean=ids["clean"], risk=ids["PURE002"], effect=ids["PURE001"],
                             unknown=ids["PURE003"], verified=ids["clean"] + ids["PURE002"])
    require(counts == [sum(row[key] for row in result.values())
                       for key in ("total", "clean", "effect", "risk", "unknown")],
            "Cohorts do not reconcile with the 17 methods")
    return result


def field(output):
    # Select before examining the diagnostic. Unknown and effectful bodies both stay
    # in the denominator. Count each method once, including any injected failures.
    rows = re.findall(r" eligible=(\d+) clean=(\d+) effect=(\d+) risk=(\d+) unknown=(\d+)$", output, re.M)
    require(len(rows) == 7, "Missing checkout or sample projects")
    counts = [sum(map(int, column)) for column in zip(*rows)]
    total, clean, effect, risk, unknown = counts
    require(total == 17 and total == sum(counts[1:]) and
            "PASS Controls clock=17 guid=17 mutable=17 indirect=17" in output.splitlines() and
            output.rstrip().endswith(f"PASS Field checked {total} injected clock reads"), "Incomplete field run")
    transfer = {}
    for name, expected in (("LegacyOrders", 5), ("LegacyOrdersOptIn", 5), ("Playground", 2),
                           ("DisplaySource", 2), ("DisplayDll", 2)):
        row, = re.findall(rf"^Transfer {name} total=(\d+) clean=(\d+) effect=(\d+) risk=(\d+) unknown=(\d+)$",
                          output, re.M)
        n, good, bad, risk_count, unverified = map(int, row)
        require(n == expected == good + bad + risk_count + unverified, f"Invalid {name} results")
        transfer[name] = dict(total=n, clean=good, effect=bad, risk=risk_count, unknown=unverified,
                              verified=good + risk_count)
    review, = re.findall(r"^(?:PASS SyntaxFacts reviewed=1 stale=1 assumed=1 mvid=[0-9a-f-]+|SKIP SyntaxFacts .+)$",
                         output, re.M)
    groups = cohorts(output, counts)
    reviewed = review.startswith("PASS ")
    offline = "PASS External IL keywordBody=within-subset keywordType=within-subset" in output.splitlines()
    require(not reviewed or (offline and groups["external"]["unknown"] == 1),
            "Expected the original Roslyn call to remain unverified after the separate policy test")
    trust = dict(offline="within-subset" if offline else None, valid_pin="PURE005" if reviewed else None,
                 stale_pin=["PURE004", "PURE003"] if reviewed else None)
    return dict(total=total, clean=clean, effect=effect, risk=risk, unknown=unknown, verified=clean + risk,
                transfers=transfer, syntax_facts=review, controls=total * 4, cohorts=groups, trust=trust)


def contracts(package, out, collector, baseline):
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
            if baseline:
                command.extend(["--baseline", baseline])
            if framework == "net10.0":
                command = [collector, "collect", "--nologo", "-t", "20000", "-f", "cobertura",
                           "-o", out / "coverage.xml", "-s", ROOT / "eng/coverage.xml", *command]
            log = run(*command, log=out / (framework + ".log"))
            if baseline:
                require("PASS package upgrade" in log, f"Missing {framework} upgrade check")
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


def population(census):
    return [(r["Project"], r["File"], r["Line"], r["Column"], r["Method"], r["Result"])
            for r in census["Methods"]]


def measure(package, out, collector, pairs, baseline=None, companion=None):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    run("git", "diff", "--exit-code", "--quiet", commit, "--", ".")
    digest = sha256(package.read_bytes()).hexdigest()
    assets = inventory.contents(ci.PACKAGE, package)
    examples = ci.inspect_package(package)
    run("dotnet", "run", "--project", "tests/PackageProof", "-c", "Release", "--", package, commit)
    with TemporaryDirectory() as directory:
        for sdk, framework in ci.TARGETS:
            ci.check_first_use(package, Path(directory), sdk, framework, examples)
            ci.check_delivery(package, Path(directory), sdk, framework, examples)
            ci.check_shipping(package, Path(directory), sdk, framework, examples)
            ci.check_invoice(package, Path(directory), sdk, framework, examples)
            ci.check_replay(package, Path(directory), sdk, framework, examples)
            ci.check_prevention(package, Path(directory), sdk, framework, examples)
    value_collections.verify(package)
    coverage = contracts(package, out, collector, baseline)
    result = field(run("dotnet", "run", "--project", "tests/Field", "-c", "Release", "--",
                       "--census", out / "census.json", "--package", package, log=out / "field.log"))
    census = json.loads((out / "census.json").read_bytes())
    require(result["transfers"]["DisplaySource"]["clean"] == 2 and
            result["transfers"]["DisplayDll"]["unknown"] == 2, "Unexpected project or DLL verification")
    arguments = ["--package", package, "--out", out / "performance.json"]
    if baseline:
        previous = sha256(baseline.read_bytes()).hexdigest()
        prior = field(run("dotnet", "run", "--project", "tests/Field", "-c", "Release", "--no-build", "--",
                          "--census", out / "baseline-census.json", "--package", baseline, log=out / "baseline.log"))
        old = json.loads((out / "baseline-census.json").read_bytes())
        require(old["SourceTextSha256"] == census["SourceTextSha256"] and
                population(old) == population(census), "Different product census inputs")
        arguments.extend(["--companion", companion])
        run(sys.executable, "-B", "eng/compare.py", *arguments, "--baseline", baseline, "--rounds", str(pairs))
    else:
        run(sys.executable, "-B", "eng/performance.py", *arguments, "--pairs", str(pairs))
    perf = json.loads((out / "performance.json").read_bytes())
    identity = perf["versions"]["package"] if baseline else perf
    if baseline:
        require(previous == perf["versions"]["baseline"]["package_sha256"] == sha256(baseline.read_bytes()).hexdigest()
                and perf["rounds"] == pairs and perf["workloads"][-1]["name"] == "LegacyOrders",
                "Wrong baseline or missing project")
    require(digest == identity["package_sha256"] == sha256(package.read_bytes()).hexdigest()
            and commit == identity["commit"] and
            [w["callers"] for w in perf["workloads"]] == ([8, 128, None] if baseline else [8, 128]),
            "Measurement identity or workload mismatch")
    run("git", "diff", "--exit-code", "--quiet", commit, "--", ".")
    data = dict(package=ci.PACKAGE, version=ci.VERSION, package_sha256=digest, commit=commit,
                package_bytes=assets["bytes"], inventory=assets, field=result, coverage=[coverage],
                environment=dict(os=perf["os"], sdk=subprocess.check_output(["dotnet", "--version"], cwd=ROOT,
                                 text=True).strip(), target="net10.0 / net11.0"), checks=[], metrics=[], limitations=[])
    for name, evidence in (
            ("source-link", "PackageProof / embedded PDB / both DLLs"),
            ("consumer", "FirstCheck + DeliveryRules + ShippingRules + InvoiceRules + ReplayRules + Prevention + ValueCollections / .NET 10, 11"),
            ("tests", "net10.0.log + net11.0.log / package DLLs"),
            ("effects", f"field.log / {result['controls']} injected effects at exact source locations")):
        data["checks"].append(dict(id=name, status="pass", evidence=evidence))
    if baseline:
        data["baseline"] = dict(**perf["versions"]["baseline"], field=prior)
    for w in perf["workloads"]:
        suffix = {8: "_8", 128: "", None: "_legacy"}[w["callers"]]
        roslyn = w["roslyn"]["package"] if baseline else w["roslyn"]
        edits = roslyn["edits"]
        timings = w["summary"]
        ratio = "package_over_control" if baseline else "paired_ratio"
        if baseline:
            for name in ("package_over_baseline", "baseline_over_control"):
                for key, prefix in (("elapsed_ns", ""), ("cpu_ns", "cpu_"), ("max_rss_kib", "rss_")):
                    data["metrics"].append(dict(name=prefix + name + suffix,
                                                value=round(timings[key][name]["median"], 5), unit="x"))
        artifacts = w["artifacts"]["package"]
        measures = [
                ("consumer_dll", artifacts["dll_bytes"], "B"),
                ("paired_build_ratio", timings["elapsed_ns"][ratio]["median"], "x"),
                ("paired_cpu_ratio", timings["cpu_ns"][ratio]["median"], "x"),
                ("paired_rss_ratio", timings["max_rss_kib"][ratio]["median"], "x"),
                ("initial_document", roslyn["initial"]["document_ms"], "ms"),
                ("initial_document_allocation", roslyn["initial"]["document_allocated_bytes"], "B"),
                ("initial_full", roslyn["initial"]["subsequent_build_ms"], "ms"),
                ("initial_full_allocation", roslyn["initial"]["subsequent_build_allocated_bytes"], "B"),
                ("document_median", median(e["document_ms"] for e in edits), "ms"),
                ("document_allocation_median", median(e["document_allocated_bytes"] for e in edits), "B"),
                ("full_median", median(e["subsequent_build_ms"] for e in edits), "ms"),
                ("full_allocation_median", median(e["subsequent_build_allocated_bytes"] for e in edits), "B")]
        if w["callers"]:
            measures.extend([("generated_source", artifacts["generated_source_bytes"], "B"),
                             ("consumer_il", artifacts["il_bytes"], "B")])
        for name, value, unit in measures:
            data["metrics"].append(dict(name=name + suffix, value=round(value, 5), unit=unit))
    data["targets"] = dict(field_95=result["verified"] * 100 >= result["total"] * 95,
                           build_10=all(w["within_10_percent"] for w in perf["workloads"]))
    data["limitations"] = [
        "副作用の混入試験と誤検出の評価は別に行います。選定例の検証率だけでは正式版の可否は判断できません。",
        f"選定した静的な計算で副作用を検証できたのは {result['verified']}/{result['total']} 件。"
        f"診断なし {result['clean']}、例外の可能性 {result['risk']}、副作用 {result['effect']}、未確認 {result['unknown']}。",
        "4製品と業務例3件の選定分。全メソッドの適用率や誤診断率は示しません。仮定による判断は含みません。",
        f"同じソースで調べた4製品の通常メソッド {census['Total']} 件のうち、未確認は {census['Unknown']} 件。"
        "検査対象外の署名などを含みます。1件ごとの主な理由は census.json を参照してください。",
        ("キーワード検索は実装 DLL の本体と型初期化を別途確認。" if result["trust"]["offline"] else
         "キーワード検索の個別の DLL 検査は未実施。") +
        ("明示した仮定に PURE005、古い宣言に PURE004、呼び出しに PURE003 を確認。"
         if result["trust"]["valid_pin"] else "仮定と失効の照合は未実施。"),
        result["syntax_facts"],
        *[f"{key} で副作用を検証できたのは {x['verified']}/{x['total']} 件。既存17件とは別に集計。"
          for key, x in result["transfers"].items()],
        f"SDK {perf['sdk']} で復元後に順序を入れ替えて {pairs} 組を再ビルド。末尾 _8 は8呼び出し、_legacy は受注例、他は128呼び出し。"
        "比率は各組の比の中央値。復元後の初回ビルドは別途 performance.json の initial_build に記録。",
        "ビルドの CPU 時間は Linux wait4 のユーザー時間とシステム時間の和。RSS はプロセスごとの最大値。"
        "10% の目標は経過時間の導入後÷導入前で判定。",
        "Roslyn の1文書と続く全体の診断は、予熱3回の初回と予熱後の6編集の中央値を別に記録。"
        "コンパイルの準備は除外。割当はプロセス全体。IDE の操作時間、実行中の取消応答、一般のプロジェクトでの上限は未確認。"]
    if baseline:
        data["limitations"].append(f"rc.4 の選定分は {prior['verified']}/{prior['total']} 件。"
            f"同じ4製品の未確認は {old['Unknown']} 件。"
            "受注例は全条件で Immutability を使用。両版で既定の重大度と例外の診断位置を確認。")
    common.check_results(data)
    return data


def scope_table(data):
    rows = []
    for run in ([data["baseline"], data] if "baseline" in data else [data]):
        field = run["field"]
        for label, group in (("全体", field), ("自プロジェクト・コア", field["cohorts"]["local"]),
                             ("外部への直接呼び出しあり", field["cohorts"]["external"])):
            rows.append((run["version"], label, f"{group['verified']}/{group['total']}",
                         *(str(group[key]) for key in ("clean", "risk", "effect", "unknown"))))
    title = "選定した17件の内訳"
    note = ("95% の判定には全体を使います。検証数は診断なしと例外の可能性の合計です。"
            "直接のメソッド呼び出しが自プロジェクトか .NET のコアライブラリに限られる16件と、"
            "Roslyn のキーワード検索を呼ぶ1件を事前に分けました。"
            "仮定や個別の DLL 検査は加算しません。")
    headers = ("版", "範囲", "検証数", "診断なし", "例外の可能性", "副作用", "未確認")
    md = [f"## {title}", "", " | ".join(headers), " | ".join("---" for _ in headers)]
    md.extend(" | ".join(row) for row in rows)
    html = f'<h2>{title}</h2><div class="table-scroll" role="region" tabindex="0" aria-label="{title}">'
    html += "<table><thead><tr>"
    html += "".join(f'<th scope="col">{h}</th>' for h in headers) + "</tr></thead><tbody>"
    for row in rows:
        html += "<tr>" + "".join(f"<td>{escape(cell)}</td>" for cell in row) + "</tr>"
    return "\n".join([*md, "", note, ""]), html + f"</tbody></table></div><p>{note}</p>"


def write(data, out):
    targets = [label + ("達成" if data["targets"][key] else "未達")
               for key, label in (("field_95", "参考・従来の選定例の検証率95%以上　"), ("build_10", "ビルド時間の増加10%以内　"))]
    markdown = common.render(data) + "\n## 開発目標の判定\n\n" + "".join("- " + s + "\n" for s in targets)
    detail, table = scope_table(data)
    markdown += "\n" + detail
    (out / "quality.json").write_bytes(report.encode(data))
    (out / "quality.md").write_text(markdown, encoding="utf-8")
    body = "<h2>開発目標と測定条件</h2>" + "".join("<p>" + escape(line) + "</p>" for line in targets)
    body += table + "".join("<p>" + escape(line) + "</p>" for line in data["limitations"])
    body += '<h2>検証記録</h2><ul>' + "".join(
        f'<li><a href="{path}">{label}</a></li>' for path, label in (
            ("quality.md", "カバレッジと実測値"), ("quality.json", "パッケージの照合情報"),
            ("field.log", "製品・業務例ごとの診断"), ("performance.json", "実行順と個別計測"),
            ("census.json", "4製品の通常メソッドと未確認の理由")))
    if "baseline" in data:
        body += '<li><a href="baseline-census.json">比較元の同じメソッドの診断</a></li>'
    body += "</ul>"
    (out / "index.html").write_bytes(report.html(ci.PACKAGE + " " + ci.VERSION, body,
                                                 brand.stylesheet() + brand.css("reports.css")))
    print(*targets, sep="\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--collector", default="dotnet-coverage")
    parser.add_argument("--baseline", type=Path, help="Also compare a trusted local rc.4 and LegacyOrders")
    parser.add_argument("--companion", type=Path, help="Immutive.Immutability.Analyzers.dll from 1.1.0 for --baseline")
    parser.add_argument("--pairs", type=int)
    args = parser.parse_args()
    if bool(args.companion) != bool(args.baseline):
        parser.error("Specify --baseline and --companion (Immutability 1.1.0) together")
    block = 6 if args.baseline else 2
    if args.pairs is None:
        args.pairs = 6 if args.baseline else 4
    if not sys.platform.startswith("linux") or args.pairs < block or args.pairs % block:
        parser.error(f"Use Linux with a positive multiple of {block} rounds")
    os.environ["DOTNET_CLI_UI_LANGUAGE"] = "en-US"
    output = args.out.resolve()
    output.mkdir(parents=True, exist_ok=False)
    write(measure(args.package.resolve(), output, args.collector, args.pairs,
                  args.baseline.resolve() if args.baseline else None,
                  args.companion.resolve() if args.companion else None), output)
