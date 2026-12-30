using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

if (args is not [var path, var package, var revision]) throw new ArgumentException("Supply repo, analyzer DLL or package and beta.8/candidate.");
var bytes = File.ReadAllBytes(package);
if (package.EndsWith(".nupkg", StringComparison.Ordinal))
{
    using var archive = ZipFile.OpenRead(package);
    using var src = archive.GetEntry("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll")!.Open();
    using var dest = new MemoryStream();
    src.CopyTo(dest);
    bytes = dest.ToArray();
}
var assembly = Assembly.Load(bytes);
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(assembly.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var markers = (IIncrementalGenerator)Activator.CreateInstance(assembly.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(file => Path.GetDirectoryName(file) == Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory()))
    .Select(file => MetadataReference.CreateFromFile(file)).ToArray();
var file = Path.Combine(path, "products/StructuralView/src/StructuralView/Engine/Runtime/StructureNode.cs");
var lines = File.ReadAllLines(file);
var field = lines.Single(line => line.Contains("readonly ImmutableArray<int> selectedPositions;"));
var method = lines.Single(line => line.Contains("internal int OriginalPosition(int slot)"));
var results = new Dictionary<string, string>();
var original = revision == "beta.8";
await Check("original", field, method, original ? "PURE003" : "PURE002");
await Check("mutable", field.Replace("readonly ", ""), method, "PURE003");
await Check("clock", field, method.Replace("?slot:", "?System.Environment.TickCount:"), "PURE001");
await Check("new identifier", field, method.Replace("selectedPositions[slot]", "selectedPositions[System.Environment.TickCount]"), "PURE001");
await Check("same input", field, method, original ? "PURE003" : "PURE002");
Console.WriteLine(JsonSerializer.Serialize(new {
    revision, runtime = Environment.Version.ToString(), roslyn = typeof(CSharpCompilation).Assembly.GetName().Version?.ToString(),
    source = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))),
    analyzer = Convert.ToHexString(SHA256.HashData(bytes)), results
}, new JsonSerializerOptions { WriteIndented = true }));

async Task Check(string name, string store, string body, string expected)
{
    var source = $$"""
        using System.Collections.Immutable;
        using Immutive.Purity;
        abstract record StructureNode
        {
            public sealed record Group : StructureNode
            {
                private object cache;
                {{store}}
                [Pure]
                {{body}}
            }
        }
        """;
    var input = CSharpCompilation.Create("Receiver", [CSharpSyntaxTree.ParseText(source)], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    CSharpGeneratorDriver.Create([markers.AsSourceGenerator()]).RunGeneratorsAndUpdateCompilation(input, out var client, out var generated);
    var errors = client.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated);
    if (errors.Any()) throw new Exception(string.Join(", ", errors));
    var findings = await client.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    var diagnostic = findings.Single();
    if (diagnostic.Id != expected) throw new Exception(name + " " + diagnostic);
    results.Add(name, diagnostic.Id + " " + diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
}
