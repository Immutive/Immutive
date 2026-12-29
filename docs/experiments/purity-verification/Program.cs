using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

// Run once per trusted local Purity package. Only the analyzer and marker
// generator are executed. Neither sample library nor client is executed.
if (args is not [var path, "beta.2" or "beta.3"])
    throw new ArgumentException("Supply one trusted local nupkg and its expected beta.2 or beta.3 version.");
using var archive = ZipFile.OpenRead(path);
using var source = archive.GetEntry("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll")!.Open();
using var bytes = new MemoryStream();
source.CopyTo(bytes);
var module = Assembly.Load(bytes.ToArray());
var revision = module.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
if (revision.Split('+')[0] != "1.0.0-" + args[1]) throw new Exception("Unexpected analyzer version");
Console.WriteLine(revision);
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(module.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var marker = (IIncrementalGenerator)Activator.CreateInstance(module.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var framework = new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) };
const string policy = "[assembly: Immutive.Purity.PureByDefault]";
const string clock = "static class Rate { public static int Value => System.Environment.TickCount; }";
const string constant = "static class Rate { public const int Value = 1; }";
const string call = "pricing::Cost.Price(1)";
var shared = CSharpSyntaxTree.ParseText(
    "public static class Cost { public static int Price(int x) => Rate.Value; }", path: "Shared.cs");
bool old = args[1] == "beta.2";
await Check("clock, unmarked", clock, false, old ? null : "PURE003");
await Check("clock, default", clock, true, old ? null : "PURE001");
await Check("constant, default", constant, true, null);
await Check("clock, default again", clock, true, old ? null : "PURE001");

CSharpCompilation Compile(string name, string text, MetadataReference? dependency = null)
{
    var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
    var raw = CSharpCompilation.Create(name, [shared, CSharpSyntaxTree.ParseText(text, path: name + ".cs")],
        dependency == null ? framework : [..framework, dependency], options);
    CSharpGeneratorDriver.Create(marker).RunGeneratorsAndUpdateCompilation(raw, out var output, out var generated);
    var errors = output.GetDiagnostics().Concat(generated).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0) throw new Exception(string.Join("\n", errors.Select(d => d.ToString())));
    return (CSharpCompilation)output;
}

async Task Check(string scenario, string rate, bool selected, string? expected)
{
    var producer = Compile("Prices", (selected ? policy : "") + rate);
    var client = Compile("Client", $"extern alias pricing; {policy} {constant} static class C {{ static int F() => {call}; }}",
        producer.ToMetadataReference(aliases: ["pricing"]));
    var diagnostics = await client.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    if (expected == null ? !diagnostics.IsEmpty :
        diagnostics is not [{ Severity: DiagnosticSeverity.Error } d] || d.Id != expected ||
        d.Location.SourceTree?.FilePath != "Client.cs" ||
        d.Location.SourceTree.GetText().ToString(d.Location.SourceSpan) != call)
        throw new Exception($"{scenario} expected {expected}, got {string.Join(", ", diagnostics)}");
    Console.WriteLine($"{scenario} => {expected ?? "no diagnostic"}");
}
