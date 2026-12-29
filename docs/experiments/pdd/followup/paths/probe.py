"""From any directory, run with python3 and a local .NET SDK. No product writes."""
from pathlib import Path
from shutil import copytree, copy2, ignore_patterns
from subprocess import check_output, CalledProcessError
from tempfile import TemporaryDirectory
from time import perf_counter
from xml.etree import ElementTree as ET
import json
import z3 as z

here = Path(__file__).resolve().parent
repo = here.parents[4]
config = repo / "examples/ConfigurationEditor"
orders = repo / "examples/BusinessDataManagement"


def query(claim, expected):
    solver = z.Solver()
    solver.set(timeout=5000)
    solver.add(claim)
    status = solver.check()
    if status != expected:
        raise RuntimeError((status, solver.reason_unknown()))
    return solver.model() if status == z.sat else None


# Independent specification. Three positive quantities. Dropping either
# small row alone still leaves an excess, yet editing one large row suffices.
a, b, c, cap, fresh = z.Ints("a b c limit fresh")
base = z.And(cap >= 4, cap <= 12, a >= 3, b >= 1, c >= 1,
             a <= cap, b <= cap, c <= cap, a+b+c == cap+2,
             a+b > cap, a+c > cap)
model = query(base, z.sat)
limit, *units = [model[t].as_long() for t in [cap, a, b, c]]
query(z.And(base, z.Or(a-2 < 1, a-2+b+c > cap, cap+2 > 64)), z.unsat)
query(z.And(base, fresh >= 1, z.Or(a+fresh+c <= cap, a+b+fresh <= cap)), z.unsat)
# With excess 2, dropping either small row must still leave an excess.
# The chosen constraints force each of these quantities to be exactly 1.
query(z.And(base, z.Or(b != 1, c != 1, a != cap)), z.unsat)
print("Z3", z.get_version_string(), "SAT limit", limit, "rows", units, "UNSAT 3 negated laws")


def once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Recheck the source boundary: {old}")
    return text.replace(old, new)


def prepare(root, mode):
    target = root / "examples" / mode
    target.mkdir(parents=True)
    project = ET.parse(config / "ConfigurationEditor.csproj")
    project.getroot().set("Sdk", "Microsoft.NET.Sdk")
    ET.SubElement(project.find("PropertyGroup"), "OutputType").text = "Exe"
    items = project.find("ItemGroup")
    for item in items.findall("EmbeddedResource"):
        items.remove(item)
    for ref in items.findall("ProjectReference"):
        ref.set("Include", ref.get("Include").replace("StructuralView.Blazor", "StructuralView.Editing"))
    project.write(target / "Replay.csproj")
    for file in (here / "Replay.cs", here / "Locations.cs", config / "DraftRules.cs",
                 orders / "Model.cs", orders / "Catalog.cs"):
        copy2(file, target)
    settings = (config / "Model.cs").read_text()
    ledger = (orders / "Ledger.cs").read_text()
    book = ledger[:ledger.index("internal sealed record OrderPage")]
    if mode == "reroute":
        settings = once(settings, "relative ? Capacity : null",
                        "relative ? Pool.AppendMember(nameof(Limits.Minimum)) : null")
        book = once(book, "p == null ? nameof(Line.Product) : nameof(Line.Quantity)",
                    "nameof(Line.Product)")
    (target / "Configuration.cs").write_text(settings)
    (target / "Book.cs").write_text(book)
    # Use the actual app's Validate loop. Supply the catalog and the snapshot
    # after releasing order 2 directly, with Japanese rendering and no UI.
    ui = (orders / "Workspace.razor").read_text()
    validate = ui[ui.index("    private IEnumerable<EditProblem> Validate("):ui.index("    private string Total()")]
    validate = once(validate, "private IEnumerable", "internal IEnumerable")
    validate = once(validate, "Data.Catalog, ledger.Current.Without(order)", "catalog, basis")
    (target / "Preview.cs").write_text("""
using Immutive.StructuralView.Editing;
namespace BusinessDataManagement;
internal sealed class Preview(Catalog catalog, Book basis)
{
    private const long order = 2;
    private const string defaultCustomer = "Walk-in";
    private static string L(string en, string jp) => jp;
""" + validate + "}\n")
    return target


with TemporaryDirectory(dir=here) as folder:
    root = Path(folder)
    print("SDK", check_output(["dotnet", "--version"], cwd=root, text=True).strip(), flush=True)
    for product in ("Immutability", "StructuralView", "ValueCollections"):
        rel = Path("products", product)
        copytree(repo / rel / "src", root / rel / "src", ignore=ignore_patterns("bin", "obj"))
        copy2(repo / rel / "Directory.Build.props", root / rel)
    results = []
    for mode in ("original", "reroute"):
        target = prepare(root, mode)
        start = perf_counter()
        try:
            check_output(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                          "-p:NuGetAudit=false", "-v:q"], cwd=target, text=True)
        except CalledProcessError as error:
            print(error.output)
            raise
        print(mode, "build incl. restore (s)", round(perf_counter()-start, 3))
        line = check_output(["dotnet", "bin/Release/net10.0/Replay.dll", mode,
                             *map(str, [limit, *units])], cwd=target, text=True)
        current = json.loads(line)
        results.append(current)
        print(current["checks"])
        for item in current["cost"]:
            print(item["caseId"], "median us", "full", item["fullCheckUs"],
                  "resolve", item["locateUs"], "single-field search", item["searchUs"])
    if any(len(result["cases"]) != 6 for result in results):
        raise RuntimeError("Missing scenarios")
    for before, after in zip(*[result["cases"] for result in results], strict=True):
        if before["caseId"] != after["caseId"]:
            raise RuntimeError("Mismatched replay order")
        changed = [k for k in before if before[k] != after[k]]
        if changed != ["targets"]:
            raise RuntimeError((changed, before, after))
        print(before["caseId"], before["codes"], before["targets"], "->", after["targets"],
              "single-field fixes:", before["fixes"])
    print("2/2 rerouting mutations detected by paths, 0/2 by verdict + codes + Japanese messages.")
