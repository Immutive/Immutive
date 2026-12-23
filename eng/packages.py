"""Local-feed experiment only. No upload, release or Source Link certification."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
from time import monotonic
from xml.etree import ElementTree as ET
from zipfile import ZipFile

PRODUCTS = Path(__file__).resolve().parents[1] / "products"
SV, VC, IMM = (PRODUCTS / p for p in ("StructuralView", "ValueCollections", "Immutability"))
CORE, INV, COLL = "Immutive.StructuralView", "Immutive.Invariants", "Immutive.ValueCollections"
IMM_ID = "Immutive.Immutability"
VC_PROJECT_URL = "https://github.com/Immutive/Immutive/tree/main/products/ValueCollections"
VAL, EDIT = CORE + ".Validation", CORE + ".Editing"
EXPECTED = {
    CORE: set(), INV: set(), VAL: {CORE, INV}, EDIT: {CORE, VAL},
    CORE + ".Blazor": {EDIT}, CORE + ".WinForms": {EDIT}, CORE + ".Wpf": {EDIT},
    COLL: set(), IMM_ID: set(),
}

SMOKE = """
global using Immutive.Immutability;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.ValueCollections;

var first = Window.Create(10, 20);
var second = Window.Create(10, 21);
IValueList<int> snapshot = [first.Start, first.End];
IValueList<int> equivalent = new ValueList<int>([10, 20]);
var schema = StructureSchema.From<Window>("window");
var projection = schema.Select(schema.GetField<int>(nameof(Window.End)));
if (projection.Compare(first, second).Changes.Count() != 1 ||
    !snapshot.Equals(equivalent) || Window.TryCreate(30, 20, out _, out var errors) ||
    errors.Count != 1 || errors[0].Code != "Order")
    throw new Exception("Cross-product contract failed");
Console.WriteLine("PASS net10.0 isolated package consumer");

[GenerateInvariantFactory]
public sealed partial class Window
{
    public int Start { get; }
    public int End { get; }
    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start <= end;
}


[Immutable] sealed record Good(int Id, string Name);
"""


def run(cwd, *args):
    started = monotonic()
    subprocess.run(["dotnet", *args], check=True, cwd=cwd)
    print(f"{cwd.name} {' '.join(map(str, args[:2]))} {monotonic()-started:.2f}s", flush=True)


def head():
    return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=PRODUCTS, text=True).strip()


def sources(folder, feed):
    report = folder / "sources.json"
    run(SV, "run", "--project", "eng/SourceLink", "-c", "Release", "--", *sorted(feed.glob("*.nupkg")), report)
    modules = json.loads(report.read_text())
    counts = {}
    for module in modules:
        docs = module["map"]["documents"]
        expected = f"https://raw.githubusercontent.com/Immutive/Immutive/{head()}/*"
        if docs.get("/_/*") != expected:
            raise ValueError((module["name"], docs, expected))
        checked = 0
        for doc in module["documents"]:
            name = doc["path"]
            if not name.startswith("/_/products/") or "/obj/" in name:
                continue
            rel = name[3:]
            data = subprocess.check_output(["git", "show", "HEAD:" + rel], cwd=PRODUCTS.parent)
            if hashlib.sha256(data).hexdigest() != doc["hash"]:
                raise ValueError(name)
            checked += 1
        if not checked:
            raise ValueError(("Missing source", module["name"]))
        counts[module["name"]] = checked
    print("PASS Source Link", len(modules), "modules", sum(counts.values()), "source documents")


def pack(feed, *, reviewed_floor=None):
    versions = {}
    for name, dependencies in EXPECTED.items():
        root = {COLL: VC, IMM_ID: IMM}.get(name, SV)
        project = name.removeprefix("Immutive.") if name.startswith(CORE) else name
        flags = ["-p:RepositoryUrl=https://github.com/Immutive/Immutive"]
        if name == COLL:
            flags.append("-p:PackageProjectUrl=" + VC_PROJECT_URL)
        if name == IMM_ID:
            stamp = subprocess.check_output(["git", "log", "-1", "--pretty=%ct"], cwd=root, text=True)
            flags.append("-p:DeterministicTimestamp=" + stamp.strip())
        if name == VAL and reviewed_floor:
            flags.extend(reviewed_floor(versions[INV]))
        run(root, "pack", "src/" + project, "-c", "Release", "-o", feed, *flags)
        added = set(feed.glob("*.nupkg")) - set(versions.values())
        if len(added) != 1:
            raise ValueError(f"Expected one new nupkg for {name}: {added}")
        package = added.pop()
        with ZipFile(package) as archive:
            metadata = ET.fromstring(archive.read(name + ".nuspec"))
            actual = metadata.findtext(".//{*}id")
            version = metadata.findtext(".//{*}version")
            refs = {node.attrib["id"] for node in metadata.findall(".//{*}dependency")
                    if node.attrib["id"].startswith("Immutive.")}
            if actual != name or refs != dependencies or package.name != f"{name}.{version}.nupkg":
                raise ValueError((package, actual, version, refs, dependencies))
            print(f"PASS {name} {version} {package.stat().st_size} bytes, Immutive dependencies {sorted(refs)}")
            if name == COLL and metadata.findtext("{*}metadata/{*}projectUrl") != VC_PROJECT_URL:
                raise ValueError("Unexpected ValueCollections project page")
            repo = metadata.find(".//{*}repository")
            print("PROVENANCE", name, repo.attrib if repo is not None else "absent")
            if repo is None or repo.get("url") != "https://github.com/Immutive/Immutive" or repo.get("commit") != head():
                raise ValueError("Package repository must match the trial commit")
            docs = [x for x in archive.namelist() if x.lower() == "readme.md"]
            if docs:
                readme = archive.read(docs[0]).decode("utf-8-sig")
                links = re.findall(r"https://github.com/Immutive/(?:StructuralView|ValueCollections)/(?:tree|blob)/[a-f0-9]{64}/",readme)
                print("LEGACY README REFERENCES", name, len(links))
                if links:
                    raise ValueError("Monorepo commit in a legacy README URL")
            versions[name] = package
    return {name: path.name[len(name)+1:-len(".nupkg")] for name, path in versions.items()}


def consume(folder, feed, versions):
    client = folder / "client"
    client.mkdir()
    shutil.copyfile(VC / "global.json", client / "global.json")
    refs = "".join(f'<PackageReference Include="{name}" Version="[{versions[name]}]" />'
                   for name in (CORE, INV, COLL, IMM_ID))
    (client / "Client.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
        <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
        <TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
      <ItemGroup>{refs}</ItemGroup>
    </Project>""", encoding="utf-8")
    (client / "Program.cs").write_text(SMOKE, encoding="utf-8")
    (client / "NuGet.Config").write_text(
        '<configuration><packageSources><clear/><add key="local" value="../feed"/></packageSources>'
        '<fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>', encoding="utf-8")
    run(client, "restore", "--configfile", "NuGet.Config", "--packages", folder / "empty-cache",
        "--no-http-cache")
    assets = json.loads((client / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    required = {key + "/" + versions[key] for key in (CORE, INV, COLL, IMM_ID)}
    if {k for k in assets["libraries"] if k.startswith("Immutive.")} != required:
        raise ValueError("The offline consumer restored a different package set")
    run(client, "run", "--no-restore", "-c", "Release")
    for name, field in [("IMM001", "int[]"), ("IMM002", "IReadOnlyList<int>"),
                        ("IMM002", "Immutive.ValueCollections.ValueList<int>"),
                        ("IMM002", "Immutive.ValueCollections.ValueList<int[]>")]:
        (client / "Bad.cs").write_text(f"[Immutable] sealed record Bad({field} Data);\n", encoding="utf-8")
        result = subprocess.run(["dotnet", "build", "--no-restore", "-c", "Release"], cwd=client,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                                env={**os.environ, "DOTNET_CLI_UI_LANGUAGE": "en"})
        errors = set(re.findall(r"error (\w+)\s*:", result.stdout))
        if result.returncode == 0 or errors != {name} or f"{name}: Bad " not in result.stdout:
            raise RuntimeError(f"Expected only {name} on Bad\n{result.stdout}")
        print(f"PASS rejected {field} with {name}", flush=True)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="imm-pack-") as tmp:
        folder = Path(tmp)
        feed = folder / "feed"
        feed.mkdir()
        consume(folder, feed, pack(feed))
        sources(folder, feed)
