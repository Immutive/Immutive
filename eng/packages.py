"""Local-feed experiment only. No upload, release or Source Link certification."""
import hashlib
import json
from pathlib import Path
import posixpath
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from time import monotonic
from xml.etree import ElementTree as ET
from zipfile import ZipFile

PRODUCTS = Path(__file__).resolve().parents[1] / "products"
SV, VC, IMM, ROLLING = (PRODUCTS / p for p in ("StructuralView", "ValueCollections", "Immutability", "RollingStatistics"))
CORE, INV, COLL = "Immutive.StructuralView", "Immutive.Invariants", "Immutive.ValueCollections"
IMM_ID = "Immutive.Immutability"
ROLLING_ID = "Immutive.RollingStatistics"
PURITY_ID = "Immutive.Purity"
STATE_MACHINES_ID = "Immutive.StateMachines"
VC_PROJECT_URL = "https://github.com/Immutive/Immutive/tree/main/products/ValueCollections"
VAL, EDIT = CORE + ".Validation", CORE + ".Editing"
EXPECTED = {
    CORE: set(), INV: set(), VAL: {CORE, INV}, EDIT: {CORE, VAL},
    CORE + ".Blazor": {EDIT}, CORE + ".WinForms": {EDIT}, CORE + ".Wpf": {EDIT},
    COLL: set(), IMM_ID: set(), ROLLING_ID: set(), PURITY_ID: set(), STATE_MACHINES_ID: set(),
}

SMOKE = """
global using Immutive.Immutability;
using System.Collections.Immutable;
using Immutive.Invariants;
using Immutive.RollingStatistics;
using Immutive.StateMachines;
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

var readings = new DoubleWindow(2);
var counts = new Int32Window(2);
readings.Push(10);
counts.Push(10);
if (readings.Push(20).SampleVariance != 50 || counts.Push(20).Mean != 15)
    throw new Exception("Unexpected rolling statistics");

var counter = new Transition<int, int>(0, (state, delta) => Decision.Accept(state + delta),
    state => state >= 0).Start();
if (counter.Handle(2) is not { Accepted: true, State: 2, Version: 1 } ||
    counter.Handle(-3) is not { Accepted: false, State: 2, Version: 1 })
    throw new Exception("Unexpected state or version after a rejected event");

// The counterexample in the guide concerns the value of the same list after an alias write.
int[] a = [1];
IImmutableList<int[]> shallow = ImmutableList.Create<int[]>(a);
IValueList<int[]> values = [a];
IImmutableList<int> original = ImmutableList.Create(a[0]);
var extended = original.Add(2);
a[0] = 2;
if (shallow[0][0] != 2 || values[0][0] != 2 || original is not [1] || extended is not [1, 2])
    throw new Exception("Unexpected snapshot or element semantics");
Console.WriteLine("PASS isolated package consumer");

[GenerateInvariantFactory]
public sealed partial class Window
{
    public int Start { get; }
    public int End { get; }
    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    [Immutive.Purity.Pure]
    private static bool Ordered(int start, int end) => start <= end;
}

[Immutable] sealed record Good(int Id, string Name);
"""

MODELS = """using Immutive.ValueCollections;
using System.Collections.Immutable;

// An assertion cannot hide a known builder.
[assembly: AssumeImmutable(typeof(ValueListBuilder<>))]
[assembly: AssumeImmutable(typeof(ValueLookupBuilder<,>))]
[assembly: AssumeImmutable(typeof(ValueMultiSetBuilder<int>))]
[assembly: AssumeImmutable(typeof(ImmutableList<int>.Builder))]

// The declared snapshot interface has a contract. Its implementers need their own proof.
sealed class External<T> : IValueCollection<T>
{
    public int Count => 0;
    public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

namespace Other { sealed class ValueList<T> {} }
"""


def collection_cases():
    """Consumer expectations independent of the analyzer's symbol list."""
    mutable, unknown = "IMM001", "IMM002"
    yield "int[]", mutable
    yield "IReadOnlyList<int>", unknown
    yield "ILookup<int, string>", unknown
    yield "External<int>", unknown
    yield "Other.ValueList<int>", unknown

    for name in (
        "IValueCollection", "IValueSequence", "IValueList", "IValueDeque", "IValueQueue", "IValueStack",
        "IValueSet", "IValueSortedSet", "ValueArray", "ValueList", "ValueDeque", "ValueQueue", "ValueStack",
        "ValueSet", "ValueSortedSet", "ValueHashSet", "ValueFrozenSet",
        "IValueMultiSet", "ValueMultiSet",
        "IImmutableList", "IImmutableQueue", "IImmutableStack", "IImmutableSet", "ImmutableArray",
        "ImmutableList", "ImmutableQueue", "ImmutableStack", "ImmutableHashSet", "ImmutableSortedSet",
    ):
        yield f"{name}<int>", None
        yield f"{name}<int[]>", mutable
        yield f"{name}<External<int>>", unknown

    # Check both key/value and element/priority, including an unknown before a mutable argument.
    for name in (
        "IValueDictionary", "IValueOrderedDictionary", "IValueSortedDictionary", "IValueMultiMap",
        "IValuePriorityQueue", "ValueDictionary", "ValueOrderedDictionary", "ValueSortedDictionary",
        "ValueSortedArrayDictionary", "ValueHashDictionary", "ValueFrozenDictionary", "ValueMultiMap",
        "IValueLookup", "ValueLookup",
        "ValuePriorityQueue", "IImmutableDictionary", "ImmutableDictionary", "ImmutableSortedDictionary",
    ):
        yield f"{name}<string, Good>", None
        yield f"{name}<int[], int>", mutable
        yield f"{name}<int, int[]>", mutable
        yield f"{name}<External<int>, int>", unknown
        yield f"{name}<int, External<int>>", unknown
        yield f"{name}<External<int>, ValueList<int[]>>", mutable

    for builder in (
        "ValueListBuilder<int>", "ValueSetBuilder<int>", "ValueQueueBuilder<int>", "ValueStackBuilder<int>",
        "ValueDequeBuilder<int>", "ValueDictionaryBuilder<int, int>", "ValueOrderedDictionaryBuilder<int, int>",
        "ValueMultiMapBuilder<int, int>", "ValuePriorityQueueBuilder<int, int>",
        "ValueLookupBuilder<int, int>", "ValueMultiSetBuilder<int>",
        "ImmutableArray<int>.Builder", "ImmutableList<int>.Builder", "ImmutableHashSet<int>.Builder",
        "ImmutableSortedSet<int>.Builder", "ImmutableDictionary<int, int>.Builder",
        "ImmutableSortedDictionary<int, int>.Builder",
    ):
        yield builder, mutable

    yield "ValueArray<IImmutableDictionary<int, IValueList<Good>>>", None
    yield "IValuePriorityQueue<int, ImmutableList<IReadOnlyList<int>>>", unknown
    yield "ImmutableQueue<ValueDictionary<ImmutableArray<int[]>, string>>", mutable
    yield "IValueList<ImmutableList<int>.Builder>", mutable
    yield "IValueLookup<int, ValueMultiSet<Good>>", None
    yield "ValueMultiSet<IValueLookup<string, int[]>>", mutable
    yield "IValueLookup<int, ValueMultiSetBuilder<int>>", mutable


def check_diagnostics(path, cases):
    run, = json.loads(path.read_text(encoding="utf-8-sig"))["runs"]
    found = {}
    for event in run["results"]:
        if event["level"] in ("note", "none"):
            continue
        location, = event["locations"]
        source = location["physicalLocation"]
        line = source["region"]["startLine"]
        if (source["artifactLocation"]["uri"].split("/")[-1] != "Models.cs" or line not in cases
                or event["level"] != "warning" or line in found):
            raise ValueError(f"Unexpected or duplicate diagnostic: {event}")
        found[line] = event["ruleId"]
    errors = [f"{field}: expected {expected}, got {found.get(line)}"
              for line, (field, expected) in cases.items() if found.get(line) != expected]
    if errors:
        raise ValueError("Unexpected collection diagnostics:\n" + "\n".join(errors))
    print(f"PASS {len(cases)} consumer cases, {len(found)} expected warnings", flush=True)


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


def check_skill(archive, name):
    slug = "structuralview" if name == CORE else name.lower().replace(".", "-")
    entry = f"skills/{slug}/SKILL.md"
    files = archive.namelist()
    if [p for p in files if p.endswith("/SKILL.md")] != [entry]:
        raise ValueError(f"Missing or ambiguous skill for {name}")
    text = archive.read(entry).decode("utf-8-sig").replace("\r\n", "\n")
    header, separator, _ = text.partition("\n---\n")
    if not (separator and header.startswith("---\n") and f"name: {slug}" in header.splitlines()
            and re.search(r"^description: +\S", header, re.M)):
        raise ValueError(f"Invalid skill header in {entry}")
    for link in re.findall(r"\]\(([^)#]+)", text):
        if not link.startswith("https://") and posixpath.normpath(
                posixpath.join("skills", slug, link)) not in files:
            raise ValueError(f"Broken package link in {entry}: {link}")


def pack(feed, *, reviewed_floor=None, only=None):
    if only is not None and (not only or not set(only) <= EXPECTED.keys() or reviewed_floor):
        raise ValueError("Select known package IDs or use the complete release feed")
    versions = {}
    for name, dependencies in EXPECTED.items():
        if only is not None and name not in only:
            continue
        root = {COLL: VC, IMM_ID: IMM, ROLLING_ID: ROLLING, PURITY_ID: PRODUCTS / "Purity",
                STATE_MACHINES_ID: PRODUCTS / "StateMachines"}.get(name, SV)
        project = name.removeprefix("Immutive.") if name.startswith(CORE) else name
        flags = ["-p:RepositoryUrl=https://github.com/Immutive/Immutive"]
        if name == COLL:
            flags.append("-p:PackageProjectUrl=" + VC_PROJECT_URL)
        if name == STATE_MACHINES_ID:
            # The product's standalone rebuild runs outside Git. Bind this package to the integrated checkout.
            flags.extend(["-p:EnableSourceLink=true", "-p:EnableSourceControlManagerQueries=true",
                          "-p:ContinuousIntegrationBuild=true", "-p:PublishRepositoryUrl=true"])
        if name in (IMM_ID, STATE_MACHINES_ID):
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
            check_skill(archive, name)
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
            for doc in ("README.md", "README.ja.md"):
                readme = archive.read(doc).decode("utf-8-sig")
                links = re.findall(r"https://github.com/Immutive/(?:StructuralView|ValueCollections)/(?:tree|blob)/[a-f0-9]{64}/",readme)
                print("LEGACY README REFERENCES", name, doc, len(links))
                if links:
                    raise ValueError("Monorepo commit in a legacy README URL")
            versions[name] = package
    return {name: path.name[len(name)+1:-len(".nupkg")] for name, path in versions.items()}


def consume(folder, feed, versions):
    # One annotated type per source line lets us check all diagnostics in the same build as the smoke test.
    cases = dict(enumerate(collection_cases(), len(MODELS.splitlines()) + 1))
    models = MODELS + "".join(
        f"[Immutable] sealed class Case{line} {{ public readonly {field} Data = default!; }}\n"
        for line, (field, _) in cases.items())
    names = (CORE, INV, COLL, IMM_ID, ROLLING_ID, PURITY_ID, STATE_MACHINES_ID)
    refs = "".join(f'<PackageReference Include="{name}" Version="[{versions[name]}]" />' for name in names)
    for sdk, tfm in (("10.0.405", "net10.0"), ("11.0.101", "net11.0")):
        client = folder / tfm
        cache = folder / ("cache-" + tfm)
        client.mkdir()
        cache.mkdir()
        (client / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
        (client / "Client.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>{tfm}</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><LangVersion>14.0</LangVersion>
            <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
            <WarningsNotAsErrors>IMM001;IMM002</WarningsNotAsErrors>
            <ErrorLog>$(MSBuildProjectDirectory)/compiler.sarif,version=2.1</ErrorLog>
            <NuGetAudit>false</NuGetAudit>
          </PropertyGroup>
          <ItemGroup>{refs}</ItemGroup>
        </Project>""", encoding="utf-8")
        (client / "Program.cs").write_text(SMOKE, encoding="utf-8")
        (client / "Models.cs").write_text(models, encoding="utf-8")
        (client / "NuGet.Config").write_text(
            '<configuration><packageSources><clear/></packageSources>'
            '<fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>', encoding="utf-8")
        run(client, "restore", "--configfile", "NuGet.Config", "--packages", cache, "--source", feed,
            "--no-http-cache")
        assets = json.loads((client / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
        required = {name + "/" + versions[name] for name in names}
        if {k for k in assets["libraries"] if k.startswith("Immutive.")} != required:
            raise ValueError("The offline consumer restored a different package set")
        for name in names:
            version = versions[name]
            original = feed / f"{name}.{version}.nupkg"
            package_root = cache / assets["libraries"][f"{name}/{version}"]["path"]
            entry, = (package_root / "skills").glob("*/SKILL.md")
            with ZipFile(original) as archive:
                if entry.read_bytes() != archive.read(entry.relative_to(package_root).as_posix()):
                    raise ValueError(f"Restored skill differs from {original}")
            restored = package_root / original.name.lower()
            if restored.read_bytes() != original.read_bytes():
                raise ValueError(f"Restored package differs from {original}")
        run(client, "build", "--no-restore", "-c", "Release", "-tl:off", "-clp:ErrorsOnly")
        check_diagnostics(client / "compiler.sarif", cases)
        run(client, "bin/Release/" + tfm + "/Client.dll")

    # Exercise the two packages together without adding Invariants to the StateMachines release.
    subprocess.run([sys.executable, "-B", "products/StateMachines/eng/ci.py", "--integration-feed", feed.resolve()],
                   cwd=PRODUCTS.parent, check=True)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="imm-pack-") as tmp:
        folder = Path(tmp)
        feed = folder / "feed"
        feed.mkdir()
        consume(folder, feed, pack(feed))
        sources(folder, feed)
