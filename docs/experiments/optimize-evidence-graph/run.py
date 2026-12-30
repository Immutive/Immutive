"""Collect the C# compiler's SARIF diagnostics for a disposable copy of two applications."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from render import graph

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
PROBE = HERE / "Probe/bin/Release/net10.0/Probe.dll"


def build(project, *options):
    subprocess.run(["dotnet", "build", project, "-c", "Release", "-m:1", *options], check=True)


def measure(root, source, case, features, digest):
    folder = root / case
    folder.mkdir()
    for file in source.glob("*.cs"):
        shutil.copy(file, folder)
    project, = source.glob("*.csproj")
    spec = ET.parse(project)
    # Preserve the sample's business code. Isolate feed/cache settings and capture compiler output.
    for group in spec.iter("PropertyGroup"):
        for node in list(group):
            if node.tag in ("RestorePackagesPath", "RestoreSources"):
                group.remove(node)
    props = ET.Element("PropertyGroup")
    ET.SubElement(props, "ErrorLog").text = "report.sarif;version=2.1"
    ET.SubElement(props, "RestoreAdditionalProjectSources").text = str(root / "feed")
    ET.SubElement(props, "Version").text = "0.2.0-beta.1"
    ET.SubElement(props, "ImplicitUsings").text = "enable"
    ET.SubElement(props, "Nullable").text = "enable"
    ET.SubElement(props, "Products").text = str(source.parents[2] / "products")
    ET.SubElement(props, "BillingFeatures").text = features
    # Conditions based on BillingFeatures and Version must see both before item evaluation.
    spec.getroot().insert(0, props)
    ET.SubElement(ET.SubElement(spec.getroot(), "ItemGroup"), "Analyzer", Include=str(PROBE))
    spec.write(folder / project.name, encoding="utf-8")
    if case == "shelf":
        program = folder / "Program.cs"
        old = program.read_text()
        changed = old.replace("lines.Sum(x => (long)x.Units)", "lines.Sum(x => (long)x.Shelf)")
        if old == changed:
            raise ValueError("The order example changed")
        program.write_text(changed.replace("AsEnumerable().Sum(x => (long)x.Units)",
                                           "AsEnumerable().Sum(x => (long)x.Shelf)"))
    options = ["-p:ImmutiveOptimize=off"] if case == "disabled" else []
    build(folder / project.name, "-p:EnableSourceLink=false", "-p:EnableSourceControlManagerQueries=false", *options)
    binary = folder / f"bin/Release/net10.0/{project.stem}.dll"
    if case in ("orders", "shelf", "billing"):
        subprocess.run(["dotnet", binary], check=True)
    assets = json.loads((folder / "obj/project.assets.json").read_text())["libraries"]
    if base64.b64decode(assets["Immutive.Optimize/0.2.0-beta.1"]["sha512"]) != digest:
        raise ValueError("Use a fresh NUGET_PACKAGES for this build")
    document = json.loads((folder / "report.sarif").read_text(encoding="utf-8-sig"))
    if any(r["ruleId"] == "AD0001" for run in document["runs"] for r in run["results"]):
        raise RuntimeError("An analyzer failed")
    text = graph(document)
    (HERE / f"{case}.md").write_text(text + "\n")
    return {r["message"]["text"] for run in document["runs"] for r in run["results"]
            if r["ruleId"] == "IMO480"}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("package", type=Path)
    parser.add_argument("billing", type=Path)
    args = parser.parse_args()
    build(HERE / "Probe")
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        shutil.copy(REPO / "products/Optimize/global.json", root)
        (root / "feed").mkdir()
        shutil.copy(args.package, root / "feed")
        digest = hashlib.sha512(args.package.read_bytes()).digest()
        orders = REPO / "products/Optimize/examples/Orders"
        original = measure(root, orders, "orders", "", digest)
        shelf = measure(root, orders, "shelf", "", digest)
        print("difference", sorted(original ^ shelf), flush=True)
        billing = measure(root, args.billing.resolve(), "billing",
                          "VALUES+IMM+PURE+RULES+EDIT+OPT+CHECK", digest)
        disabled = measure(root, args.billing.resolve(), "disabled",
                           "VALUES+IMM+PURE+RULES+EDIT+OPT+CHECK", digest)
        def total_reads(edges):
            return {e.split("|")[-1] for e in edges if e.startswith("read|Program.Total(")}
        if total_reads(original) != {"Line.Units"} or total_reads(shelf) != {"Line.Shelf"}:
            raise RuntimeError("Wrong projection")
        if total_reads(billing) != {"Reading.Units"}:
            raise RuntimeError("Wrong billing dependency")
        required = ("Immutive.Immutability.ImmutableAttribute", "Immutive.Purity.PureAttribute",
                    "RangeAttribute(0,9999)", "Immutive.Invariants.GenerateInvariantFactoryAttribute",
                    "MeterValue.TryCreate(", "Immutive.StructuralView.", "Immutive.ValueCollections.")
        if not all(any(part in e for e in billing) for part in required):
            raise RuntimeError("Incomplete product evidence")
        if disabled != {e for e in billing if not e.startswith("intercept|")} or len(billing - disabled) != 2:
            raise RuntimeError("Expected only the Sum and SetItem interception edges to change")
        print("PASS", len(original), len(shelf), len(billing), len(disabled))
