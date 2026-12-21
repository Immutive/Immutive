"""Unpublished Invariants package experiment. No product or publication inputs are changed."""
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
            any(not math.isfinite(t) or t <= 0 for t in pair.values()) for pair in samples):
        raise ValueError("Incomplete or invalid build pairs")
    ratios = [pair["generated"] / pair["hand"] for pair in samples]
    return [("paired_build_ratio", round(median(ratios), 5), "x"),
            ("paired_build_min", round(min(ratios), 5), "x"),
            ("paired_build_max", round(max(ratios), 5), "x"),
            *[(key + "_build", round(median(pair[key] for pair in samples), 3), "ms") for key in VARIANTS]]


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
    return [{"name": name, "value": value, "unit": unit} for name, value, unit in rows], samples


def save(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def run():
    from package_set import INVARIANTS, check_member
    from verify_invariants import verify
    from verify_matrix import TARGETS

    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    current = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
    version = f"{current}-qa.g{commit[:12]}"
    costs = {}
    with TemporaryDirectory() as folder:
        home = Path(folder)
        feed = home / "feed"
        shutil.copy(ROOT / "global.json", home)
        package = feed / f"{INVARIANTS}.{version}.nupkg"
        with elapsed(costs, "pack"):
            subprocess.run(["dotnet", "pack", "src/" + INVARIANTS, "-c", "Release",
                            "--artifacts-path", home / "build", "-o", feed, "-p:Version=" + version],
                           check=True, cwd=ROOT)
            with ZipFile(package) as archive:
                check_member(archive, INVARIANTS, version, commit)
            digest = hashlib.sha256(package.read_bytes()).hexdigest()
        with elapsed(costs, "packaged_contracts"):
            verify(home, feed, version, dict(os.environ, NUGET_PACKAGES=str(home / "contracts-cache")),
                   standalone_only=True)
        metrics, samples = measure(home, feed, version, costs)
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
                "coverage": [], "metrics": metrics,
                "limitations": [
                    "未公開の開発版。行・分岐カバレッジ、実行時性能、増分ビルド、With は未測定。",
                    f"サイズと時間は {TARGET} Release、整数3項目・1制約の {MODELS} 型。確認コードを含む利用側 DLL 内に IL を含む。",
                    f"復元と生成ファイル書き出しを除外。対ごとの生成版時間 / 手書き版時間の中央値（{PAIRS} 対、交互順）。",
                    "手書き版は同じランタイムでアナライザーを除外。比率は実測であり理論下限や速度保証ではない。"]})
        for mode in ("build", "verify"):
            with elapsed(costs, "report_" + mode):
                subprocess.run([sys.executable, HERE / "report.py", mode, out / "input.json", package, out,
                                "--id", INVARIANTS, "--version", version, "--commit", commit,
                                "--repeat", "5"], check=True)
        print("BUILD_PAIRS_MS", json.dumps(samples))
        print((out / "quality.md").read_text(encoding="utf-8"))
        save(out / "timing.json", {"package_sha256": digest, "pairs_ms": samples, "stages_s": costs})
        shutil.copy(package, out)
