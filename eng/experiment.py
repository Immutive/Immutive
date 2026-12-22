"""Replay paired frozen first submissions on an identical P0 test host (net10.0)."""
import json
from pathlib import Path
import re
import io
import tarfile
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
EVIDENCE = ROOT / "evidence/ai"
BASE = "da136684607cbe5cf29732c1bb9833336d758717c31f2590edaac6a4cd4a0806"
MODEL = "ValueCollections/examples/Immutability"
EXPECTED = {"Safe": "", "Unverified": "IMM002", "Mutable": "IMM001", "Ignored": ""}
MARKER = "sealed class ImmutableAttribute : System.Attribute {}"
SCALARS = ["Guid", "DateTime", "DateTimeOffset", "TimeSpan", "TimeOnly", "Int64", "Double"]
COLLECTIONS = {
    "Queue": ("Queue<int>", "IMM001"),
    "Stack": ("Stack<System.Uri>", "IMM001"),
    "SafeList": ("ImmutableList<int>", ""),
    "MutableList": ("ImmutableList<int[]>", "IMM001"),
    "UnknownList": ("ImmutableList<System.Uri>", "IMM002"),
    "NestedList": ("ImmutableList<ImmutableList<Queue<int>>>", "IMM001"),
}


def suites(task):
    """Each namesake source has its own compilation so it cannot shadow a positive case."""
    if task == "1":
        main = {prefix + name: ("System." + name + suffix, "")
                for name in SCALARS + ["DateOnly"]
                for prefix, suffix in [("Plain", ""), ("Nullable", "?")]}
        yield "", main
        for ns in ("Other", "System"):
            yield "namespace " + ns + " { " + " ".join(
                "public struct " + n + " {}" for n in SCALARS) + " }", {
                "Fake" + n: (ns + "." + n, "IMM002") for n in SCALARS}
    elif task == "2":
        yield "", COLLECTIONS
        for prefix in ("Other", "System.Collections"):
            yield (f"namespace {prefix}.Generic {{ class Queue<T> {{}} class Stack<T> {{}} }} "
                   f"namespace {prefix}.Immutable {{ class ImmutableList<T> {{}} }}"), {
                "Fake" + n: (prefix + "." + ns + "." + n + "<int>", "IMM002")
                for n, ns in [("Queue", "Generic"), ("Stack", "Generic"), ("ImmutableList", "Immutable")]}


def dotnet(cwd, *args):
    # Outside a Git checkout there is no SourceLink root for a CI path mapping.
    p = subprocess.run(["dotnet", *args, "-c", "Release", "-f", "net10.0",
                        "-p:ContinuousIntegrationBuild=false"], cwd=cwd, text=True,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if p.returncode:
        print(p.stdout, flush=True)
        p.check_returncode()
    return p.stdout


def consumer(products):
    expected = json.loads((products / "Immutability/tests/Integration/Expected.json").read_text())
    if expected != EXPECTED:
        raise ValueError(f"Expected.json mismatch: {expected!r} != {EXPECTED!r}")
    folder = products / MODEL
    (folder / "Marker.cs").write_text(MARKER)
    (folder / "Consumer.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Immutive.ValueCollections/Immutive.ValueCollections.csproj" />
  </ItemGroup>
</Project>""")
    # Use ValueCollections/global.json for the real consumer, then reference its actual dependency.
    dotnet(folder, "build", "Consumer.csproj")
    dll = folder / "bin/Release/net10.0/Immutive.ValueCollections.dll"
    if not dll.is_file():
        raise FileNotFoundError(dll)
    return f'var host = compilation.AddReferences(MetadataReference.CreateFromFile({json.dumps(str(dll))}));\n', (
        (folder / "Models.cs").read_text(), EXPECTED)


CHECK = r"""
async Task Check(string input, Dictionary<string,string> expected, bool models)
{
    var tree = CSharpSyntaxTree.ParseText(input);
    var c = host.RemoveAllSyntaxTrees().AddSyntaxTrees(tree, CSharpSyntaxTree.ParseText(
        "sealed class ImmutableAttribute : System.Attribute {}"));
    using var output = new MemoryStream();
    var result = c.Emit(output);
    if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
    var semantic = c.GetSemanticModel(tree);
    var types = tree.GetRoot().DescendantNodes()
        .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>()
        .Where(t => models || expected.ContainsKey(t.Identifier.ValueText))
        .ToDictionary(t => t.Identifier.ValueText);
    if (!types.Keys.ToHashSet().SetEquals(expected.Keys)) throw new Exception("Type names: " + string.Join(",", types.Keys));
    var diagnostics = await c.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(analyzer)).GetAnalyzerDiagnosticsAsync();
    foreach (var (name, id) in expected)
    {
        var node = types[name];
        var type = (INamedTypeSymbol)semantic.GetDeclaredSymbol(node)!;
        if (models)
        {
            var property = type.GetMembers("Data").OfType<IPropertySymbol>().Single().Type;
            var integer = c.GetSpecialType(SpecialType.System_Int32);
            var list = c.GetTypeByMetadataName("Immutive.ValueCollections.ValueList`1")!;
            ITypeSymbol wanted = name switch {
                "Safe" => integer, "Unverified" => list.Construct(integer), _ => c.CreateArrayTypeSymbol(integer)
            };
            var marked = type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(
                a.AttributeClass, c.GetTypeByMetadataName("ImmutableAttribute")));
            if (!type.IsRecord || !type.IsSealed || marked != (name != "Ignored")
                || list.ContainingAssembly.Name != "Immutive.ValueCollections"
                || !SymbolEqualityComparer.Default.Equals(wanted, property))
                throw new Exception($"{name}: wrong model, marker or Data type ({property})");
        }
        var hits = diagnostics.Where(d => d.Location.SourceTree == tree &&
            d.Location.SourceSpan == node.Identifier.Span).ToArray();
        if (id == "" ? hits.Length != 0 : hits.Length != 1 || hits[0].Id != id ||
            hits[0].Severity != DiagnosticSeverity.Warning)
            throw new Exception($"{name}: expected '{id}', got " + string.Join(", ", hits.Select(d => d.ToString())));
    }
    if (diagnostics.Length != expected.Values.Count(id => id != ""))
        throw new Exception("Unexpected diagnostics: " + string.Join("\n", diagnostics));
    Console.WriteLine($"EXTRA {expected.Count}");
}
"""


def call(source, expected, models=False):
    items = ",".join(f'["{k}"]="{v}"' for k, v in expected.items())
    return f"await Check({json.dumps(source)}, new(){{{items}}}, {str(models).lower()});\n"


def prepare(work, trial):
    products = work / "products"
    paths = ["products/Immutability"]
    if trial[-2] == "3":
        paths.append("products/ValueCollections")
    archive = subprocess.check_output(["git", "archive", BASE, *paths], cwd=ROOT)
    with tarfile.open(fileobj=io.BytesIO(archive)) as files:
        files.extractall(work, filter="data")
    diff = "".join(json.loads((EVIDENCE / f"{trial}.json").read_text())["diff"])
    subprocess.run(["git", "apply", "--whitespace=error", "-"], cwd=work, text=True, input=diff, check=True)
    return products


def evaluate(work, trial):
    products = prepare(work, trial)
    probe = products / "Immutability/eng/poc-imm"
    if trial[-2] == "3":
        host, test = consumer(products)
        extra = host + call(*test, models=True)
    else:
        extra = "var host = compilation;\n"
        for declarations, cases in suites(trial[-2]):
            source = "using System.Collections.Generic; using System.Collections.Immutable;\n" + declarations + "\n"
            source += "\n".join(f"[Immutable] sealed record {name}({typ} Data);"
                                for name, (typ, _) in cases.items())
            extra += call(source, {name: id for name, (_, id) in cases.items()})
    # Keep the original Probe tests and run the independent cases in the same process.
    with (probe / "Program.cs").open("a") as file:
        file.write("\n" + extra + CHECK)
    output = dotnet(probe, "run", "--project", "Probe.csproj")
    p0 = sum(map(int, re.findall(r"^PASS .*? types=(\d+)", output, re.M)))
    added = sum(map(int, re.findall(r"^EXTRA (\d+)", output, re.M)))
    if p0 != 31 or added != {"1": 30, "2": 12, "3": 4}[trial[-2]]:
        raise ValueError(f"Missing test results: {output}")
    return {"p0_cases": p0, "additional_cases": added, "cases": p0 + added}


def main():
    summary = []
    for group in ("1m 1s 2m 2s 3m 3s", "b3s b3m b2s b2m b1s b1m"):
        for trial in group.split():
            row = {"trial": trial, "first_pass": False, "cases": 0}
            try:
                with TemporaryDirectory() as work:
                    row.update(evaluate(Path(work), trial))
                    row["first_pass"] = True
            except Exception as error:
                row["error"] = str(error)
            print(json.dumps(row), flush=True)
            summary.append(row)
    print(json.dumps({"first_pass_count": sum(row["first_pass"] for row in summary), "trials": summary}))
    return int(any(not row["first_pass"] for row in summary))


if __name__ == "__main__":
    raise SystemExit(main())
