"""Compare clean builds with no Purity, beta.5 and the current candidate."""
import argparse
from hashlib import sha256
from itertools import permutations
import json
import os
from pathlib import Path
import platform
import shutil
import sys
import tempfile

if __package__:
    from . import performance as perf
else:
    import performance as perf

ARMS = ("control", "baseline", "package")
ORDERS = tuple(permutations(ARMS))
LEGACY = perf.ROOT.parent / "StructuralView"
COMPANION = "Immutive.Immutability"


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def immutable(temp, companion=None):
    if companion is not None:
        # Use the same analyzer and generator even across separate invocations.
        if companion.name != COMPANION + ".Analyzers.dll" or not companion.is_file():
            raise ValueError("Expected a trusted Immutive.Immutability.Analyzers.dll")
        return shutil.copyfile(companion, temp / companion.name)

    # Resolve the same sibling source used by the snapshot tests once, outside
    # the measurements. The three builds all load this analyzer and generator.
    output = temp / "sibling"
    project = perf.ROOT.parent / "Immutability/src" / COMPANION
    perf.run(perf.ROOT, "build", project, "-c", "Release", "-m:1", "-p:NuGetAudit=false",
             "-p:UseSharedCompilation=false", "--artifacts-path", output)
    binary, = (output / "bin").rglob(COMPANION + ".Analyzers.dll")
    return shutil.copyfile(binary, temp / binary.name)


def legacy(root, arm):
    folder = root / arm
    folder.mkdir()
    for name in ("Order.cs", "LegacyOrders.csproj"):
        shutil.copyfile(LEGACY / "examples/LegacyOrders" / name, folder / name)
    shutil.copyfile(LEGACY / "Directory.Build.props", folder / "Directory.Build.props")
    policy = "[assembly: Immutive.Immutability.ImmutableByDefault]\n"
    analyzer = ""
    if arm != "control":
        policy += "[assembly: Immutive.Purity.PureByDefault]\n"
        analyzer = f'<Analyzer Include="../../{arm}-files/*.dll" />'
    (folder / "Selection.cs").write_text(policy, encoding="utf-8")
    (folder / ".editorconfig").write_text("root = true\n", encoding="utf-8")
    (folder / "Directory.Build.targets").write_text(f"""<Project>
  <PropertyGroup>
    <ErrorLog>obj/diagnostics.sarif,version=2.1</ErrorLog>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
    <CompilerGeneratedFilesOutputPath>obj/generated</CompilerGeneratedFilesOutputPath>
  </PropertyGroup>
  <ItemGroup>
    <Analyzer Include="../../{COMPANION}.Analyzers.dll" />
    {analyzer}
  </ItemGroup>
</Project>""", encoding="utf-8")
    perf.run(folder, "restore", "-m:1", "-p:NuGetAudit=false")
    return folder


def legacy_build(folder, runner):
    report = folder / "obj/diagnostics.sarif"
    report.unlink(missing_ok=True)
    _, stats = perf.invoke(folder, *perf.BUILD)
    binary = folder / "bin/Release" / perf.TARGET / "LegacyOrders.dll"
    output = perf.run(folder, runner, "--legacy-output", binary)
    rows = json.loads(report.read_bytes())["runs"][0]["results"]
    diagnostics = sorted((item["ruleId"], item["level"], item["locations"][0]["physicalLocation"]["region"]["startLine"],
                          item["message"]["text"]) for item in rows if item["ruleId"].startswith(("PURE", "IMM")))
    if folder.name == "control":
        valid = not diagnostics
    else:
        valid = [d[:3] for d in diagnostics] == [("PURE002", "note", 18), ("PURE002", "note", 22)]
    if not valid:
        raise ValueError(f"Unexpected {folder.name} diagnostics: {diagnostics}")
    return stats, {"output": output, "dll_bytes": binary.stat().st_size,
                   "dll_sha256": digest(binary), "diagnostics": diagnostics}


def summary(samples, metric):
    columns = {arm: [row[arm][metric] for row in samples] for arm in ARMS}
    result = {arm: perf.summarize(values) for arm, values in columns.items()}
    for numerator, denominator in (("baseline", "control"), ("package", "control"), ("package", "baseline")):
        ratios = [x / y for x, y in zip(columns[numerator], columns[denominator])]
        result[f"{numerator}_over_{denominator}"] = perf.summarize(ratios)
    return result


def measure(temp, runners, size, rounds):
    name = str(size) if size else "LegacyOrders"
    root = temp / name
    root.mkdir()
    folders = {a: perf.prepare(root, a, size) if size else legacy(root, a) for a in ARMS}

    def build(arm):
        folder = folders[arm]
        if size:
            return perf.build(folder, size)
        return legacy_build(folder, runners.get(arm, runners["package"]))

    # Take an unmodified first build in each folder before the negative probe.
    # This is a single warm-up observation per arm, outside the balanced rounds.
    initial, artifacts = {}, {}
    for arm in ARMS:
        initial[arm], artifacts[arm] = build(arm)
    for arm, folder in folders.items():
        if artifacts[arm]["output"] != artifacts["control"]["output"]:
            raise ValueError("Order output differs by arm")
        for f in folders["control"].glob("*.cs"):
            if f.name != "Selection.cs" and f.read_bytes() != (folder / f.name).read_bytes():
                raise ValueError(f"Input mismatch: {f.name}")
        if arm != "control":
            if size:
                perf.clock_probe(folder / "Adjuster.cs", "n + delta", "n + System.Environment.TickCount")
            else:
                perf.clock_probe(folder / "Order.cs", "Price * Quantity", "System.Environment.TickCount")
    rows = []
    for i in range(rounds):
        order = ORDERS[i % len(ORDERS)]
        row = {"order": order}
        for arm in order:
            row[arm], actual = build(arm)
            if actual != artifacts[arm]:
                raise ValueError(f"Build output changed for {name} {arm}")
        rows.append(row)
    stats = {key: summary(rows, key) for key in perf.BUILD_METRICS}
    roslyn = {arm: json.loads(perf.run(temp, runner, folders[arm])) for arm, runner in runners.items()}
    return {"name": name, "callers": size, "artifacts": artifacts, "initial_build": initial,
            "samples": rows, "summary": stats,
            "within_10_percent": stats["elapsed_ns"]["package_over_control"]["median"] <= 1.10, "roslyn": roslyn}


def compare(temp, package, baseline, rounds, companion=None):
    perf.setup(temp)
    runners, versions = {}, {}
    runners["baseline"], versions["baseline"] = perf.install(temp, baseline, "baseline", "1.0.0-beta.5")
    runners["package"], versions["package"] = perf.install(temp, package)
    sibling = immutable(temp, companion)
    fixed = digest(sibling)
    workloads = []
    for size in (*perf.SIZES, None):
        workload = measure(temp, runners, size, rounds)
        workloads.append(workload)
        report = workload["summary"]["elapsed_ns"]
        print(workload["name"], {k: round(v["median"], 4) for k, v in report.items() if "_over_" in k}, flush=True)
    if fixed != digest(sibling) or (companion is not None and fixed != digest(companion)):
        raise ValueError("Companion changed during measurement")
    if digest(package) != versions["package"]["package_sha256"] or digest(baseline) != versions["baseline"]["package_sha256"]:
        raise ValueError("Package changed during measurement")
    return {"id": perf.PRODUCT, "versions": versions, "sdk": perf.SDK, "os": platform.platform(),
            "architecture": platform.machine(), "rounds": rounds, "warmups": 1, "build": ["dotnet", *perf.BUILD],
            "legacy": {"source_sha256": digest(LEGACY / "examples/LegacyOrders/Order.cs"),
                       "immutability_sha256": fixed, "provided": companion is not None,
                       "PURE003_build_severity": "default"},
            "workloads": workloads}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--baseline", type=Path, required=True)
    parser.add_argument("--companion", type=Path, help="Reuse a trusted Immutive.Immutability.Analyzers.dll")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--rounds", type=int, default=6)
    args = parser.parse_args()
    if not sys.platform.startswith("linux") or args.rounds < 6 or args.rounds % len(ORDERS):
        parser.error("Use Linux and a positive multiple of six rounds")
    if any(args.out.resolve() == path.resolve() for path in (args.package, args.baseline, args.companion) if path):
        parser.error("Choose a separate report path")
    os.environ.update(DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
                      DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1", DOTNET_CLI_USE_MSBUILD_SERVER="0")
    with tempfile.TemporaryDirectory() as directory:
        result = compare(Path(directory), args.package.resolve(), args.baseline.resolve(), args.rounds, args.companion)
    args.out.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
