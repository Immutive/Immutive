"""Measure a local candidate or the exact file prepared for a release. Never publish."""
from contextlib import contextmanager
import hashlib
import json
import math
import os
from pathlib import Path
import platform
import shutil
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
MODELS = 40
PAIRS = 6
TARGET = "net10.0"
VARIANTS = ("hand", "generated")


@contextmanager
def elapsed(costs, name):
    start = time.perf_counter()
    yield
    costs[name] = round(time.perf_counter() - start, 6)
    print(f"QUALITY {name} {costs[name]} s", flush=True)


def source():
    harness = (HERE / "Consumer.cs.in").read_text(encoding="utf-8")
    model = (HERE / "Factory.cs.in").read_text(encoding="utf-8")
    names = [f"Window{i:02}" for i in range(MODELS)]
    calls = "\n".join(f"{name}.Check();" for name in names)
    return harness.replace("CHECK_MODELS", calls) + "".join(model.replace("WindowNN", name) for name in names)


def project(variant, version):
    generated = variant == "generated"
    define = "<DefineConstants>GENERATED</DefineConstants>" if generated else ""
    exclude = '' if generated else ' ExcludeAssets="analyzers"'
    return f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>{TARGET}</TargetFramework><OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>{define}
  </PropertyGroup>
  <ItemGroup><PackageReference Include="Immutive.Invariants" Version="[{version}]"{exclude} /></ItemGroup>
</Project>"""


def summarize(samples):
    if len(samples) != PAIRS or any(set(pair) != set(VARIANTS) or
            any(type(t) not in (int, float) or not math.isfinite(t) or t <= 0 for t in pair.values()) for pair in samples):
        raise ValueError("Incomplete or invalid build pairs")
    ratios = [pair["generated"] / pair["hand"] for pair in samples]
    return [("paired_build_ratio", round(median(ratios), 5), "x"),
            ("paired_build_min", round(min(ratios), 5), "x"),
            ("paired_build_max", round(max(ratios), 5), "x"),
            *[(key + "_build", round(median(pair[key] for pair in samples), 3), "ms") for key in VARIANTS]]


def edit_model(program):
    # Rename one property in the first model and its checks. Both variants must compile the edit.
    first, mark, rest = program.partition("public sealed partial class Window01")
    if not mark or "Count { get; }" not in first:
        raise ValueError("The incremental model fixture changed")
    return first.replace("Count { get; }", "Items { get; }").replace(
        "Count) = (", "Items) = (").replace("value.Count", "value.Items").replace(
        "equal.Count", "equal.Items") + mark + rest


def incremental(home, run, env, costs):
    from verify_matrix import launch

    program = source()
    changed = edit_model(program)
    builds = ("build", "--no-restore", "-c", "Release", "-v:q")
    records = {}
    with elapsed(costs, "incremental"):
        for name in VARIANTS:
            (home / name / "Other.cs").write_text("internal enum Other { V = 0 }", encoding="utf-8")
            run(name, *builds)
        for kind in ("unchanged", "model", "unrelated"):
            pairs = records[kind] = []
            for i in range(PAIRS):
                pair = {}
                for name in (VARIANTS if i % 2 == 0 else reversed(VARIANTS)):
                    app = home / name
                    dll = app / "bin/Release" / TARGET / "Models.dll"
                    before = hashlib.sha256(dll.read_bytes()).digest()
                    if kind == "model":
                        (app / "Program.cs").write_text(program if i % 2 else changed, encoding="utf-8")
                    if kind == "unrelated":
                        (app / "Other.cs").write_text(f"internal enum Other {{ V = {i + 1} }}", encoding="utf-8")
                    start = time.perf_counter_ns()
                    run(name, *builds)
                    pair[name] = (time.perf_counter_ns() - start) / 1e6
                    if (before == hashlib.sha256(dll.read_bytes()).digest()) != (kind == "unchanged"):
                        raise ValueError(f"{kind}: unexpected output from {name}")
                    subprocess.run(launch(dll, TARGET), cwd=app, env=env, check=True)
                pairs.append(pair)
    return records


def measure(home, feed, version, costs):
    from verify_matrix import launch

    def run(name, *args):
        return subprocess.run(["dotnet", *args], cwd=home / name, env=env, check=True)

    build = ("build", "--no-restore", "--no-incremental", "-c", "Release", "-v:q")
    rows = []
    samples = []
    with elapsed(costs, "restore_and_warmup"):
        env = dict(os.environ, NUGET_PACKAGES=str(home / "consumer-cache"))
        for name in VARIANTS:
            app = home / name
            app.mkdir()
            (app / "Models.csproj").write_text(project(name, version), encoding="utf-8")
            (app / "Program.cs").write_text(source(), encoding="utf-8")
            run(name, "restore", "--source", feed)
            run(name, *build)
            dll = app / "bin/Release" / TARGET / "Models.dll"
            subprocess.run(launch(dll, TARGET), cwd=app, env=env, check=True)
    with elapsed(costs, "paired_builds"):
        for index in range(PAIRS):
            pair = {}
            for name in (VARIANTS if index % 2 == 0 else reversed(VARIANTS)):
                start = time.perf_counter_ns()
                run(name, *build)
                pair[name] = (time.perf_counter_ns() - start) / 1e6
            samples.append(pair)
    rows.extend(summarize(samples))
    with elapsed(costs, "execute_and_measure_size"):
        for name in VARIANTS:
            app = home / name
            dll = app / "bin/Release" / TARGET / "Models.dll"
            # Check both binaries built with normal settings. The program inspects its own PE.
            il = int(subprocess.check_output(launch(dll, TARGET), cwd=app, env=env))
            prefix = "consumer" if name == "generated" else "hand"
            rows.extend([(prefix + "_dll", dll.stat().st_size, "B"), (prefix + "_il", il, "B")])
        # This final build writes files to disk. None of it is in the build ratios above.
        run("generated", *build, "-p:EmitCompilerGeneratedFiles=true")
        files = list((home / "generated/obj").rglob("*.Factory.g.cs"))
        if len(files) != MODELS:
            raise ValueError(f"Expected {MODELS} generated files, got {len(files)}")
        rows.extend([("generated_source", sum(f.stat().st_size for f in files), "B"),
                     ("generated_files", len(files), "files")])
    edits = incremental(home, run, env, costs)
    for kind, pairs in edits.items():
        rows.extend((kind + "_" + key, value, unit) for key, value, unit in summarize(pairs))
    return [{"name": n, "value": v, "unit": u} for n, v, u in rows], samples, edits


def save(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def run(release_feed=None):
    from quality import report
    from quality.runtime_coverage import measure_runtime
    from quality.publication import write_record
    from package_set import INVARIANTS, check_member
    from verify_invariants import verify
    from verify_matrix import TARGETS

    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    current = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/InvariantsVersion")
    version = current if release_feed else f"{current}-qa.g{commit[:12]}"
    costs = {}
    with TemporaryDirectory() as folder:
        home = Path(folder)
        feed = home / "feed"
        shutil.copy(ROOT / "global.json", home)
        package = feed / f"{INVARIANTS}.{version}.nupkg"
        with elapsed(costs, "pack"):
            if release_feed:
                feed.mkdir()
                shutil.copyfile(release_feed / package.name, package)
            else:
                subprocess.run(["dotnet", "pack", "src/" + INVARIANTS, "-c", "Release",
                                "--artifacts-path", home / "build", "-o", feed, "-p:Version=" + version],
                               check=True, cwd=ROOT)
            with ZipFile(package) as archive:
                check_member(archive, INVARIANTS, version, commit)
            digest = hashlib.sha256(package.read_bytes()).hexdigest()
        with elapsed(costs, "packaged_contracts"):
            verify(home, feed, version, dict(os.environ, NUGET_PACKAGES=str(home / "contracts-cache")),
                   standalone_only=True)
        with elapsed(costs, "runtime_coverage"):
            coverage = measure_runtime(home, package, TARGETS)
        metrics, samples, edits = measure(home, feed, version, costs)
        with elapsed(costs, "collect"):
            out = ROOT / "artifacts/quality/invariants"
            out.mkdir(parents=True, exist_ok=True)
            save(out / "input.json", {
                "schema": 1, "package": INVARIANTS, "version": version, "commit": commit,
                "package_sha256": digest,
                "environment": {"os": platform.system() + " " + platform.machine(),
                                "sdk": subprocess.check_output(["dotnet", "--version"], cwd=home, text=True).strip(),
                                "target": ", ".join(TARGETS)},
                "checks": [
                    {"id": "tests", "status": "pass",
                     "evidence": "tests/InvariantsContracts + eng/verify_invariants.py 診断の肯定・否定例"},
                    {"id": "consumer", "status": "pass",
                     "evidence": f"実 nupkg を隔離復元。{MODELS} 型の作成、境界値と拒否結果を両実装で検査"}],
                "coverage": coverage, "metrics": metrics,
                "limitations": [
                    "配布候補の測定。実際の公開状態と署名は配布元で別途確認。" if release_feed else "未公開の開発候補。",
                    "行・分岐は単独契約テストで計測したランタイムだけ。生成器・Analyzer・生成先・実行時性能は未計測。",
                    "増分は同じソース、1型のプロパティ名、無関係なファイルの列挙値の3条件。DLL と実行結果を時間外に確認。",
                    f"サイズと時間は {TARGET} Release、整数3項目・1制約の {MODELS} 型。確認コードを含む利用側 DLL 内に IL を含む。",
                    f"復元と生成ファイル書き出しを除外。対ごとの生成版時間 / 手書き版時間の中央値（{PAIRS} 対、交互順）。",
                    "手書き版は同じランタイムでアナライザーを除外。比率は実測であり理論下限や速度保証ではない。"]})
        for mode in ("build", "verify"):
            with elapsed(costs, "report_" + mode):
                subprocess.run([sys.executable, HERE / "report.py", mode, out / "input.json", package, out,
                                "--id", INVARIANTS, "--version", version, "--commit", commit,
                                "--repeat", "5"], check=True)
        run_id = os.environ.get("GITHUB_RUN_ID")
        run_url = ("https://github.com/Immutive/StructuralView/actions/runs/" + run_id +
                   "/attempts/" + os.environ.get("GITHUB_RUN_ATTEMPT", "1")) if run_id else "local"
        with elapsed(costs, "bundle"):
            result = report.bundle(out / "input.json", package, out, (INVARIANTS, version, commit),
                                   HERE / "policy.json", HERE / "history.json", run_url)
        print("QUALITY COMPARISON", result["status"])
        print("BUILD_PAIRS_MS", json.dumps(samples))
        print((out / "quality.md").read_text(encoding="utf-8"))
        save(out / "timing.json", {"package_sha256": digest, "pairs_ms": samples, "incremental_ms": edits, "stages_s": costs})
        shutil.copy(package, out)
        write_record(out, version, run_url, dict(rebuild=samples, **edits))
        if release_feed and hashlib.sha256((release_feed / package.name).read_bytes()).hexdigest() != digest:
            raise ValueError("Verified release package changed while measuring")
