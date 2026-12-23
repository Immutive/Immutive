"""配布候補。preflight が集めた同一コミットの証拠だけを共通形式へ変換する。"""
import argparse
import json
import os
from pathlib import Path
from statistics import median
import subprocess
import sys
import time
from xml.etree import ElementTree

from coverage_summary import COMPONENTS, configuration, read_report, select_report
from quality.probe import summarize
from release import attach_quality, git, read_candidate, validate_evidence
from validate import ARTIFACTS, PACKAGE_ID, ROOT, property_value, require


def load(path):
    return json.loads(path.read_text(encoding="utf-8"))


def tests(directory, counters):
    paths = list(directory.rglob("*.trx"))
    require(len(paths) == 1, f"Expected one TRX result in {directory}")
    actual = ElementTree.parse(paths[0]).find(".//{*}Counters")
    require(actual is not None and actual.attrib == counters, "TRX counters differ from verification.")
    count = int(counters["passed"])
    require(count > 0 and count == int(counters["total"]) == int(counters["executed"]),
            "Missing, skipped or failed tests.")
    return count


def collect(directory, version, commit):
    manifest, _ = read_candidate(directory / "release")
    modern = load(directory / "verification.json")
    legacy = load(directory / "legacy/legacy-verification.json")
    coverage = load(directory / "coverage-summary.json")
    probe = load(directory / "quality-probe.json")
    digest = manifest["package_sha256"]
    identity = dict(package=PACKAGE_ID, version=version, commit=commit, package_sha256=digest)
    require((manifest["version"], manifest["commit"]) == (version, commit), "Wrong candidate.")
    validate_evidence(modern, legacy, version, commit, digest)
    require(modern["package"] == legacy["package"] == PACKAGE_ID and legacy["mode"] == "legacy",
            "Wrong package or verification mode.")
    require("API baseline" in modern["steps"] and
            Path(modern["api_baseline"]).name == f"{PACKAGE_ID}.1.0.0.nupkg", "Missing ApiCompat baseline.")
    require(legacy["consumer"]["executed_target"] == legacy["tests"]["target"] == "net48" and
            legacy["consumer"]["analyzer"]["valid_consumer"] == "passed", "Missing Framework execution.")
    require(all(probe[k] == v for k, v in identity.items()) and probe["metrics"], "Wrong or empty probe.")

    require(summarize(probe["samples"]) == probe["metrics"], "Probe summary differs from paired samples.")

    current = tests(directory / "test-results", modern["tests"])
    framework = tests(directory / "legacy/legacy-test-results", legacy["tests"]["counters"])
    require(coverage["commit"] == commit and coverage["working_tree_dirty"] is False and
            modern["coverage"]["status"] == coverage["status"] == "measured" and
            coverage["test_run"] == dict(status="passed", exit_code=0, counters=modern["tests"]),
            "Unverified coverage.")
    raw, sha = select_report(list((directory / "test-results").rglob("coverage.cobertura.xml")))
    require(sha == coverage["report_sha256"], "Cobertura digest mismatch.")
    measured = read_report(raw, ROOT, configuration(ROOT) | {"dotnet_sdk": modern["dotnet_sdk"]})
    require(all(coverage[k] == v for k, v in measured.items()), "Coverage summary differs from Cobertura.")
    rows = []
    for name in COMPONENTS:
        source = measured["components"][name]["handwritten"]
        require(source == modern["coverage"]["components"][name]["handwritten"],
                "Verification and coverage totals differ.")
        rows.append({"component": name, **{k: [source[k]["covered"], source[k]["total"]]
                                          for k in ("lines", "branches")}})
    target = measured["measurement"]["target_framework"]
    checks = [
        ("consumer", "eng/validate.py の隔離したパッケージ利用例と Windows の最小ホストで診断を検査"),
        ("source-link", "eng/check_debug_symbols.cs で配布 DLL と検証コミットを照合"),
        ("tests", f"{target} は {current} 件、net48 は {framework} 件。各 TRX の全件が成功"),
        ("api", "ApiCompat で公開済み 1.0.0 と API を比較"),
    ]
    return dict(schema=1, **identity,
                environment=dict(os="Linux / Windows", sdk=modern["dotnet_sdk"], target=f"{target} / net48"),
                checks=[dict(id=k, status="pass", evidence=v) for k, v in checks],
                coverage=rows, metrics=probe["metrics"], limitations=[
                    "開発用候補。公開済みの同じ版番号の配布物とは区別する。",
                    f"行・分岐は {target} の手書き部分のみ。生成部分は除外。net472 はコンパイルのみ。",
                    "Linux で int 4096 件を新規配列に非圧縮でコピー。要素領域 16384 B は総割当量の最適値ではない。",
                    "paired_time_ratio は各ペアの ValueArray / ImmutableArray.CreateRange の時間比の中央値。理論限界は未算出。",
                ])


def check_history(base):
    from quality import report

    relative = "eng/quality/history.json"
    # Only the initial adoption can have no committed history in the PR base.
    previous = None
    if base and git("ls-tree", base, "--", relative):
        previous = json.loads(git("show", f"{base}:./{relative}"), object_pairs_hook=report.unique)
    report.check_history(report.read_json(ROOT / relative), PACKAGE_ID, previous)


def main():
    from quality import report

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--attach", action="store_true", help="Bind the report to a freshly prepared candidate.")
    parser.add_argument("--run-url", default="local")
    args = parser.parse_args()
    check_history(os.environ.get("PR_BASE_SHA"))
    commit = git("rev-parse", "HEAD")
    version = property_value(ROOT / "Directory.Build.props", "Version")
    source = ARTIFACTS / "quality-input.json"
    package = ARTIFACTS / "release" / f"{PACKAGE_ID}.{version}.nupkg"
    durations = []
    for _ in range(5):
        start = time.perf_counter()
        payload = collect(ARTIFACTS, version, commit)
        source.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        durations.append(round(1000 * (time.perf_counter() - start), 3))
    print(f"collect ms={durations} median={median(durations)}", flush=True)
    for op in ("build", "verify"):
        start = time.perf_counter()
        subprocess.run([sys.executable, "eng/quality/report.py", op, source, package, ARTIFACTS / "quality",
                        "--id", PACKAGE_ID, "--version", version, "--commit", commit, "--repeat", "5"],
                       cwd=ROOT, check=True)
        print(f"{op} CLI with 5 iterations incl. startup: {time.perf_counter() - start:.3f} s", flush=True)

    directory = ARTIFACTS / "quality"
    config = ROOT / "eng/quality"
    bundle = (source, package, directory, (PACKAGE_ID, version, commit),
              config / "policy.json", config / "history.json", args.run_url)
    result = report.bundle(*bundle)
    report.bundle(*bundle, verify=True)
    if result["status"] in ("review", "no-baseline"):
        print("::warning::Performance comparison needs review. See the job summary.")
    if args.attach:
        require(args.run_url != "local", "A release candidate requires a CI run.")
        attach_quality(ARTIFACTS / "release", directory / "site", load(ARTIFACTS / "quality-probe.json")["samples"])


if __name__ == "__main__":
    main()
