"""Opt-in comparison from Workflows sources and two local packages. Run on Linux."""
import argparse
from collections import Counter
from hashlib import sha256
import json
import os
from pathlib import Path
import platform
import re
import shutil
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory
from urllib.parse import urlsplit
import xml.etree.ElementTree as ET
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[3]))
from eng import measure_build as bench

# Labels set from the original declarations, before checking the analyzer. M = reachable array,
# Dictionary or HashSet. U = read-only interface or delegate. S = fields satisfy the contract.
LABELS = {
    "Audit": "M:Sheet S:Cell M:Inventory M:Bin",
    "Catalog": "U:Product",
    "Changes": "M:OldSheet M:Sheet S:Stop M:Route",
    "Explore": "M:Inventory M:Depot M:Plan S:Slot M:Reserves",
    "Export": "M:Dispatch M:DispatchLine S:Parcel U:Report",
    "Import": "S:Offer S:Price S:Feed",
    "Inventory": "S:Bin M:Rack M:Depot M:Network S:Balance M:Part M:Assembly U:Carton S:Seal M:Load M:Shipment",
    "Localization": "S:StockTotal M:CountSheet",
    "Metadata": "S:DeliveryCharge",
    "Preview": "M:Hall S:Section S:Seats S:Template",
    "Pricing": "S:Service S:Amounts S:Quote M:Plan S:Rate S:Offer",
    "Program": "",
    "Restock": "S:Scan S:Bin S:Product M:Stock",
    "Rules": "S:Tournament S:Team S:Player S:PlayerName",
    "Translation": "S:Estimate",
}
RECORD = re.compile(r"^( *)(?:internal|private) (?:sealed record |readonly record struct )(\w+)\(")
SV = "Immutive.StructuralView"
BINARY = Path("Release/net10.0/Workflows.dll")


def stage(path, feed, name):
    with ZipFile(path) as archive:
        spec = ET.fromstring(archive.read(name + ".nuspec")).find("{*}metadata")
    version = spec.findtext("{*}version")
    if spec.findtext("{*}id") != name or not re.fullmatch(r"\d+\.\d+\.\d+(?:-[a-z0-9.]+)?", version):
        raise ValueError(path)
    data = path.read_bytes()
    (feed / f"{name}.{version}.nupkg").write_bytes(data)
    return dict(version=version, sha256=sha256(data).hexdigest(), commit=spec.find("{*}repository").get("commit"))


def consumer(work, root, packages):
    # Keep the source files, linked resources and project properties. Exclude project builds.
    folder = root / "examples/Workflows"
    folder.mkdir(parents=True)
    shutil.copy(work.parents[1] / "Directory.Build.props", root)
    resources = root / "tests/DisplayContracts"
    resources.mkdir(parents=True)
    for path in (work.parents[1] / "tests/DisplayContracts").glob("EstimateLabels*.resx"):
        shutil.copy(path, resources)
    if len(list(resources.glob("*.resx"))) != 3:
        raise ValueError("Missing or unexpected resources")
    for path in work.glob("*.cs"):
        shutil.copy(path, folder)
    if {p.stem for p in folder.glob("*.cs")} != set(LABELS):
        raise ValueError("Review Workflows sources")
    project = ET.parse(work / "Workflows.csproj")
    props = project.find("PropertyGroup")
    framework = props.find("TargetFrameworks")
    framework.tag, framework.text = "TargetFramework", "net10.0"
    ET.SubElement(props, "WarningsNotAsErrors").text = "IMM001;IMM002"
    ET.SubElement(props, "NuGetAudit").text = "false"
    items = project.find("ItemGroup")
    for node in items.findall("ProjectReference"):
        items.remove(node)
    cache = root / "cache"
    for name, info in packages.items():
        ET.SubElement(items, "PackageReference", Include=name, Version=f"[{info['version']}]")
    project.write(folder / "Workflows.csproj")
    bench.run(folder, "restore", "--configfile", str(root.parent / "NuGet.Config"), "--packages", str(cache))
    for name, info in packages.items():
        archive = cache / name.lower() / info["version"] / f"{name.lower()}.{info['version']}.nupkg"
        if sha256(archive.read_bytes()).hexdigest() != info["sha256"]:
            raise ValueError(archive)
    return folder


def mark(folder):
    expected = []
    for stem, labels in LABELS.items():
        path = folder / f"{stem}.cs"
        lines = path.read_text(encoding="utf-8-sig").splitlines()
        statuses = {item[2:]: item[0] for item in labels.split()}
        for i, line in enumerate(lines):
            if found := RECORD.match(line):
                name = found[2]
                status = statuses.pop(name)
                lines[i] = found[1] + "[global::Immutive.Immutability.ImmutableAttribute] " + line.lstrip()
                if status != "S":
                    code = "IMM001" if status == "M" else "IMM002"
                    expected.append((path.name, i + 1, lines[i].index(name + "(") + 1, code))
        if statuses:
            raise ValueError(statuses)
        path.write_text("\n".join(lines) + "\n")
    return expected


def edit(folder, marked=None, other=None):
    # Existing calls pass all three arguments. Only --probe observes the new default.
    if marked is not None:
        path = folder / "Pricing.cs"
        text, count = re.subn(r"(record Service\(int Id, int Quantity, decimal Price)(?: = \d+m)?\);",
                              rf"\1 = {marked}m);", path.read_text())
        if count != 1:
            raise ValueError("Service signature changed")
        path.write_text(text)
    if other is not None:
        path = folder / "Program.cs"
        text = re.sub(r"(?m)^if .*--probe.*\n", "", path.read_text())
        probe = 'if (args is ["--probe"]) { Console.WriteLine(new Service(1, 2).Price + ",' + str(other) + '"); return 0; }'
        path.write_text(text.replace("using Workflows;", "using Workflows;\n" + probe))


def verify(folder):
    binary = folder / "bin" / BINARY
    subprocess.run(["dotnet", binary, "--check", "results.json"], cwd=folder, check=True,
                   stdout=subprocess.DEVNULL, timeout=150)
    raw = (folder / "results.json").read_bytes()
    data = json.loads(raw)
    if set(data) != {"ja-JP", "en-US"} or any(len(c) != 14 or any(len(a) != 99 for a in c.values())
                                             for c in data.values()):
        raise ValueError("Incomplete workflows")
    return sha256(raw).hexdigest()


def prepare(folder, package):
    expected = mark(folder)
    edit(folder, 0, 0)
    if not package:
        (folder / "Marker.cs").write_text(bench.MARKER)
        expected = []
    warnings = ("IMM001", "IMM002") if expected else ()
    bench.run(folder, *bench.BUILD, "-t:Rebuild", "-p:EmitCompilerGeneratedFiles=true",
              "-p:ErrorLog=report.sarif%2cversion=2.1", warnings=warnings)
    entries = json.loads((folder / "report.sarif").read_bytes())["runs"][0]["results"]
    actual = []
    for entry in entries:
        if entry["level"] == "note" and not entry["ruleId"].startswith("IMM"):
            continue
        if entry["level"] != "warning" or entry.get("suppressions"):
            raise ValueError(entry)
        loc = entry["locations"][0]["physicalLocation"]
        file = Path(urlsplit(loc["artifactLocation"]["uri"]).path).name
        actual.append((file, loc["region"]["startLine"], loc["region"]["startColumn"], entry["ruleId"]))
    if sorted(actual) != sorted(expected):
        raise ValueError((actual, expected))
    files = list((folder / "obj/Release/net10.0/generated").rglob("*.cs"))
    marker = [p for p in files if p.name == "Immutive.ImmutableAttribute.g.cs"]
    if len(marker) != int(package) or (package and
            re.sub(r"//.*", "", marker[0].read_text(encoding="utf-8-sig")).split() != bench.MARKER.split()):
        raise ValueError("Unexpected marker")
    common = {str(p.relative_to(folder)): sha256(p.read_bytes()).hexdigest() for p in files if p not in marker}
    if not common:
        raise ValueError("No shared generated sources")
    size = {"diagnostics": Counter(row[3] for row in actual), "generated_files": len(files),
            "generated_bytes": sum(p.stat().st_size for p in files),
            "dll_bytes": (folder / "bin" / BINARY).stat().st_size}
    bench.run(folder, *bench.BUILD, "-t:Rebuild", warnings=warnings)
    return size, common


def assess(rows, metric):
    stats = bench.summary(rows, metric)
    baseline = stats["control"]["median"]
    limit = max(0.1, baseline * 0.10) if metric == "seconds" else max(16384, baseline * 0.05)
    delta = [p["package"][metric] - p["control"][metric] for p in rows]
    blocks = [(a + b) / 2 for a, b in zip(delta[::2], delta[1::2])]
    center = median(blocks)
    spread = median(abs(x - center) for x in blocks)
    within = max(blocks) <= limit and center + 2 * spread <= limit
    return dict(stats, block_deltas=blocks, median_block_delta=center, mad=spread, limit=limit,
                disposition="within sample budget" if within else "remeasure")


def measure(root, args):
    os.environ.update(DOTNET_CLI_HOME=str(root), DOTNET_PROCESSOR_COUNT="1", DOTNET_NOLOGO="1",
                      DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_CLI_TELEMETRY_OPTOUT="1",
                      MSBUILDDISABLENODEREUSE="1", DOTNET_CLI_USE_MSBUILD_SERVER="0",
                      DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1", UseSharedCompilation="false")
    (root / "global.json").write_text(json.dumps({"sdk": {"version": bench.SDK, "rollForward": "disable"}}))
    if subprocess.check_output(["dotnet", "--version"], cwd=root, text=True).strip() != bench.SDK:
        raise ValueError("SDK mismatch")
    (root / "NuGet.Config").write_text("""<configuration>
      <packageSources><clear/><add key="local" value="./feed"/></packageSources>
      <fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>""")
    feed = root / "feed"
    feed.mkdir()
    packages = {SV: stage(args.structural, feed, SV), bench.ID: stage(args.analyzer, feed, bench.ID)}
    folders = {"control": consumer(args.source, root / "control", {SV: packages[SV]}),
               "package": consumer(args.source, root / "package", packages)}
    # Reference output before adding attributes or the edit probe.
    bench.run(folders["control"], *bench.BUILD)
    reference = verify(folders["control"])
    sizes, sources = {}, {}
    for arm, folder in folders.items():
        sizes[arm], sources[arm] = prepare(folder, arm == "package")
        if verify(folder) != reference:
            raise ValueError("Workflows differed after instrumentation")
    if sources["control"] != sources["package"]:
        raise ValueError("StructuralView generated output changed")
    samples = {case: [] for case in bench.CASES}
    for n in range(1, args.pairs + 1):
        order = bench.ARMS if n % 2 else bench.ARMS[::-1]
        for case in bench.CASES:
            row = {"first": order[0], "load": os.getloadavg()[0]}
            for arm in order:
                folder = folders[arm]
                edit(folder, n if case == "marked_edit" else None, n if case == "unrelated_edit" else None)
                obj = folder / "obj" / BINARY
                before = obj.stat().st_mtime_ns
                warnings = () if arm == "control" or case == "unchanged" else ("IMM001", "IMM002")
                row[arm] = bench.run(folder, *bench.BUILD, *(["-t:Rebuild"] if case == "rebuild" else []),
                                     warnings=warnings)
                if (before == obj.stat().st_mtime_ns) != (case == "unchanged"):
                    raise ValueError(f"Unexpected compiler invocation for {case}")
                actual = subprocess.check_output(["dotnet", folder / "bin" / BINARY, "--probe"], text=True,
                                                 cwd=folder).strip()
                if actual != f"{n - int(case in bench.CASES[:2])},{n - int(case != 'unrelated_edit')}":
                    raise ValueError("Stale build: " + actual)
            print(n, case, file=sys.stderr, flush=True)
            samples[case].append(row)
    for folder in folders.values():
        if verify(folder) != reference:
            raise ValueError("Workflows differed after edits")
    return dict(packages=packages, sdk=bench.SDK, os=platform.platform(), sizes=sizes, output_sha256=reference,
                samples=samples, summary={case: {metric: assess(rows, metric) for metric in ("seconds", "max_rss_kib")}
                                          for case, rows in samples.items()})


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path, help="StructuralView/examples/Workflows directory")
    cli.add_argument("structural", type=Path, help="StructuralView nupkg")
    cli.add_argument("analyzer", type=Path, help="Immutability nupkg")
    cli.add_argument("--pairs", type=int, default=8)
    args = cli.parse_args()
    if not sys.platform.startswith("linux") or args.pairs < 8 or args.pairs % 2:
        cli.error("Use Linux and at least 8 pairs, an even number")
    with TemporaryDirectory() as scratch:
        print(json.dumps(measure(Path(scratch), args), indent=2))
