"""Time paired clean builds and Roslyn edits using one local Purity package.

From products/Purity run python3 -B eng/performance.py --package FILE --out FILE.
The timings include compiler startup but exclude restore, result checks and runtime.
Linux wait4 reports user and system CPU including reaped children, and
the largest process RSS high-water mark. Record the first clean build
after restore separately from the paired rebuilds.
"""

import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import platform
import shutil
from statistics import median
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
PRODUCT = "Immutive.Purity"
ANALYZER = PRODUCT + ".Analyzers.dll"
SDK = "10.0.405"
TARGET = "net10.0"
ARMS = ("control", "package")
SIZES = (8, 128)
BUILD_METRICS = ("elapsed_ns", "cpu_ns", "max_rss_kib")
BUILD = ("build", "-c", "Release", "--no-restore", "--no-incremental", "-m:1", "-tl:off",
         "-p:UseSharedCompilation=false", "-v:q")

# These files are also the inputs to the Roslyn live-edit runner.
METHOD = """using System.Collections.Immutable;
using System.Linq;
public static class OrderINDEX
{
    public static ImmutableArray<Line> Apply(ImmutableArray<Line> lines, int extra) =>
        lines.IsDefaultOrEmpty ? ImmutableArray<Line>.Empty :
        lines.Where(x => x.Quantity > 0)
             .Select(x => x with { Quantity = Adjuster.Change(x.Quantity, extra) })
             .ToImmutableArray();
}
"""
HELPER = "public static class Adjuster { public static int Change(int n, int delta) => n + delta; }"
MAIN = """using System;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
var original = ImmutableArray.Create(new Line(1), new Line(0), new Line(3));
var total = 0;
CALLS
var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly |
            BindingFlags.Public | BindingFlags.NonPublic;
var il = Assembly.GetExecutingAssembly().GetTypes()
    .SelectMany(t => t.GetMethods(flags).Cast<MethodBase>().Concat(t.GetConstructors(flags)))
    .Sum(m => m.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0);
Console.WriteLine($"{total},{original.Sum(x => x.Quantity)},{il}");
"""


def invoke(folder, *args):
    with tempfile.TemporaryFile(mode="w+", encoding="utf-8") as log:
        start = time.monotonic_ns()
        with subprocess.Popen(["dotnet", *args], cwd=folder, stdout=log, stderr=subprocess.STDOUT) as p:
            _, status, usage = os.wait4(p.pid, 0)
            elapsed = time.monotonic_ns() - start
            p.returncode = os.waitstatus_to_exitcode(status)
        log.seek(0)
        output = log.read()
        if p.returncode:
            raise RuntimeError(output)
        return output.strip(), {"elapsed_ns": elapsed, "cpu_ns": round((usage.ru_utime + usage.ru_stime) * 1e9),
                                "max_rss_kib": usage.ru_maxrss}


def run(folder, *args):
    return invoke(folder, *args)[0]


def prepare(root, arm, size):
    folder = root / arm
    folder.mkdir()
    # Measure all package analyzers, including discovery of the code fix DLL.
    refs = f'<ItemGroup><Analyzer Include="../../{arm}-files/*.dll" /></ItemGroup>' if arm != "control" else ""
    (folder / "Consumer.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>{TARGET}</TargetFramework>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
    <CompilerGeneratedFilesOutputPath>obj/generated</CompilerGeneratedFilesOutputPath>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  {refs}
</Project>""", encoding="utf-8")
    if arm != "control":
        (folder / "Selection.cs").write_text("[assembly: Immutive.Purity.PureByDefault]", encoding="utf-8")
    (folder / "Line.cs").write_text("public readonly record struct Line(int Quantity);", encoding="utf-8")
    (folder / "Adjuster.cs").write_text(HELPER, encoding="utf-8")
    calls = []
    for i in range(size):
        (folder / f"Order{i}.cs").write_text(METHOD.replace("INDEX", str(i)), encoding="utf-8")
        calls.append(f"total += Order{i}.Apply(original, {i}).Sum(x => x.Quantity);")
    (folder / "Program.cs").write_text(MAIN.replace("CALLS", "\n".join(calls)), encoding="utf-8")
    run(folder, "restore", "-m:1", "-p:NuGetAudit=false")
    return folder


def build(folder, size):
    _, stats = invoke(folder, *BUILD)
    binary = folder / "bin/Release" / TARGET / "Consumer.dll"
    total, original, il = map(int, run(folder, binary).split(","))
    if total != size * (size + 3) or original != 4 or il <= 0:
        raise ValueError("Build output did not preserve the order calculation")
    generated = sum(p.stat().st_size for p in (folder / "obj/generated").rglob("*.cs"))
    if bool(generated) != (folder.name != "control"):
        raise ValueError("Unexpected marker generation")
    return stats, {"output": [total, original], "dll_bytes": binary.stat().st_size,
                   "il_bytes": il, "generated_source_bytes": generated}


def summarize(values):
    return {"median": median(values), "min": min(values), "max": max(values)}


def measure(temp, runner, size, pairs):
    root = temp / str(size)
    root.mkdir()
    folders = {arm: prepare(root, arm, size) for arm in ARMS}
    initial, sizes = {}, {}
    for arm, folder in folders.items():
        initial[arm], sizes[arm] = build(folder, size)
    # Confirm the analyzer actually runs in MSBuild before the pairs. A missing
    # diagnostic or an unrelated compiler failure invalidates the measurement.
    clock_probe(folders["package"] / "Adjuster.cs", "n + delta", "n + System.Environment.TickCount")
    rows = []
    for i in range(pairs):
        order = ARMS if i % 2 == 0 else ARMS[::-1]
        row = {"first": order[0]}
        for arm in order:
            row[arm], actual = build(folders[arm], size)
            if actual != sizes[arm]:
                raise ValueError("Build output changed between runs")
        rows.append(row)
    summary = {}
    for key in BUILD_METRICS:
        control, package = ([row[arm][key] for row in rows] for arm in ARMS)
        ratios = [tested / baseline for tested, baseline in zip(package, control)]
        summary[key] = {"control": summarize(control), "package": summarize(package),
                        "paired_ratio": summarize(ratios),
                        "paired_delta": summarize([tested - baseline for tested, baseline in zip(package, control)])}
    metrics = json.loads(run(temp, runner, folders["package"]))
    return {"callers": size, "artifacts": sizes, "initial_build": initial, "samples": rows, "summary": summary,
            "within_10_percent": summary["elapsed_ns"]["paired_ratio"]["median"] <= 1.10,
            "roslyn": metrics}


def clock_probe(probe, before, after):
    source = probe.read_bytes()
    if source.count(before.encode()) != 1:
        raise ValueError(f"Expected a single edit in {probe}")
    probe.write_bytes(source.replace(before.encode(), after.encode()))
    try:
        run(probe.parent, *BUILD)
    except RuntimeError as failure:
        if not any(f"{probe.name}(" in line and "error PURE001" in line for line in str(failure).splitlines()):
            raise
    else:
        raise ValueError("Clock dependency escaped the package build")
    finally:
        probe.write_bytes(source)


def setup(temp):
    (temp / "global.json").write_text(json.dumps({"sdk": {"version": SDK, "rollForward": "disable"}}))
    (temp / "NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
    if run(temp, "--version") != SDK:
        raise ValueError("Unexpected SDK")


def install(temp, package, arm="package", version=None):
    content = package.read_bytes()
    modules = temp / f"{arm}-files"
    modules.mkdir()
    with ZipFile(package) as zip_file:
        spec = ET.fromstring(zip_file.read(PRODUCT + ".nuspec"))
        version = version or ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
        if spec.findtext(".//{*}id") != PRODUCT or spec.findtext(".//{*}version") != version:
            raise ValueError("Unexpected package identity")
        if len(set(zip_file.namelist())) != len(zip_file.namelist()) or zip_file.testzip():
            raise ValueError("Corrupt or duplicated package entries")
        for name in (ANALYZER, PRODUCT + ".CodeFixes.dll"):
            (modules / name).write_bytes(zip_file.read("analyzers/dotnet/cs/" + name))
    probe = temp / f"Performance-{arm}"
    shutil.copytree(ROOT / "tests/Performance", probe, ignore=shutil.ignore_patterns("obj", "bin"))
    run(probe, "build", "-c", "Release", "-m:1", "-p:UseSharedCompilation=false", "-p:NuGetAudit=false",
        "-p:CandidateAnalyzer=" + str(modules / ANALYZER))
    runner = probe / "bin/Release" / TARGET / "Performance.dll"
    if (runner.parent / ANALYZER).read_bytes() != (modules / ANALYZER).read_bytes() or content != package.read_bytes():
        raise ValueError("Analyzer package changed during setup")
    return runner, {"version": version, "package_sha256": sha256(content).hexdigest(),
                    "commit": spec.find(".//{*}repository").get("commit")}


def record(temp, package, pairs):
    setup(temp)
    runner, info = install(temp, package)
    return {"id": PRODUCT, **info, "sdk": SDK,
            "os": platform.platform(), "architecture": platform.machine(), "pairs": pairs,
            "warmups": 1, "build": ["dotnet", *BUILD],
            "baseline": "Same calculation without marker or analyzers. Package loads both analyzer DLLs.",
            "workloads": [measure(temp, runner, n, pairs) for n in SIZES]}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--pairs", type=int, default=4)
    options = parser.parse_args()
    if not sys.platform.startswith("linux") or options.pairs < 2 or options.pairs % 2:
        parser.error("Use Linux and an even number of pairs of at least 2")
    os.environ.update(DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
                      DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1", DOTNET_CLI_USE_MSBUILD_SERVER="0")
    with tempfile.TemporaryDirectory() as directory:
        report = record(Path(directory), options.package.resolve(), options.pairs)
    options.out.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    for item in report["workloads"]:
        ratio = item["summary"]["elapsed_ns"]["paired_ratio"]["median"]
        print(f'{item["callers"]} callers, median paired build cost {100 * (ratio - 1):+.1f}%')
