using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

if (args.Length != 2) throw new ArgumentException("Supply an Immutive checkout and a trusted Purity package.");
using var file = ZipFile.OpenRead(args[1]);
using var input = file.GetEntry("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll")!.Open();
using var bytes = new MemoryStream();
input.CopyTo(bytes);
var assembly = Assembly.Load(bytes.ToArray());
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(assembly.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var marker = (IIncrementalGenerator)Activator.CreateInstance(assembly.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(f => Path.GetDirectoryName(f) == Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory()))
    .Select(f => MetadataReference.CreateFromFile(f)).ToArray();
var options = new CSharpParseOptions(LanguageVersion.CSharp14);
SyntaxNode Read(string name) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(args[0], "products",
    "StructuralView", "src", "StructuralView", name)), options).GetRoot();
var model = Read("Definitions.Metadata.cs").DescendantNodes().OfType<RecordDeclarationSyntax>()
    .Single(t => t.Identifier.Text == "StructureFieldContract").ToString();
var key = Read("Definitions.Rules.cs").DescendantNodes().OfType<MethodDeclarationSyntax>()
    .Single(m => m.Identifier.Text == "RuleKey");
var projection = key.DescendantNodes().OfType<SimpleLambdaExpressionSyntax>().Single().Body.ToString();
var path = Read("Definitions.Selection.cs").DescendantNodes().OfType<ClassDeclarationSyntax>()
    .Single(t => t.Identifier.Text == "DefinitionPath").ToString();

Console.WriteLine(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
const string optIn = "[Immutive.Immutability.Immutable]\n";
const string probe = """

    static class Probe
    {
        internal static StructureFieldContract Before(string comparisonId)
            => new StructureFieldContract().WithComparison(comparisonId);
        internal static StructureFieldContract After(string comparisonId)
            => new(comparisonId: comparisonId);
    }
    """;
await Check("original", model + probe, ("WithComparison", "PURE003"), ("Before", "PURE003"), ("After", "PURE003"));
await Check("opt-in", optIn + model + probe, ("WithComparison", "PURE002"), ("Before", "PURE002"), ("After", "PURE002"));
await Check("clock in constructor", optIn + model.Replace("Validate(unitId);",
    "var clock = Environment.TickCount; Validate(unitId);") + probe,
    ("WithComparison", "PURE001"), ("Before", "PURE001"), ("After", "PURE001"));
var getter = model.Replace("UnitId = unitId;", "unit = unitId;")
    .Replace("public string? UnitId { get; }",
        "private readonly string? unit; public string? UnitId => Environment.TickCount == 1 ? null : unit;");
await Check("clock in getter", optIn + getter + probe,
    ("WithComparison", "PURE001"), ("Before", "PURE001"), ("After", "PURE002"));
await Check("effect in copy", optIn + model.Replace("new(UnitId,", "new(Environment.TickCount == 1 ? null : UnitId,") + probe,
    ("WithComparison", "PURE001"), ("Before", "PURE001"), ("After", "PURE002"));
await Check("opaque call in copy", optIn + model.Replace("new(UnitId,", "new(System.IO.Path.GetFileName(UnitId),") + probe,
    ("WithComparison", "PURE003"), ("Before", "PURE003"), ("After", "PURE002"));
await Check("restored", optIn + model + probe, ("WithComparison", "PURE002"), ("Before", "PURE002"), ("After", "PURE002"));
await Check("path", path + "\nstatic class Probe { " + key + "\n}",
    ("RuleKey", "PURE003"));
string Project(string expression) => $"static class Probe {{ internal static string Encode(string? step) => {expression}; }}";
await Check("step", Project(projection), ("Encode", "clean"));
await Check("clock in step", Project($"Environment.TickCount == 1 ? \"\" : ({projection})"), ("Encode", "PURE001"));
await Check("restored", Project(projection), ("Encode", "clean"));

async Task Check(string scenario, string source, params (string Method, string Expected)[] cases)
{
    const string preamble = """
        using System;
        using System.Globalization;
        using System.Linq;
        [assembly: Immutive.Purity.PureByDefault]

        """;
    var tree = CSharpSyntaxTree.ParseText(preamble + source, options, "Controls.cs");
    var compilation = CSharpCompilation.Create("Extract", [tree], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    CSharpGeneratorDriver.Create([marker.AsSourceGenerator(), new Immutive.Immutability.MarkerGenerator().AsSourceGenerator()],
        parseOptions: options).RunGeneratorsAndUpdateCompilation(compilation, out var bound, out var generated);
    var errors = bound.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
    if (errors.Length > 0) throw new InvalidOperationException(string.Join("\n", errors));
    var all = await bound.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    if (all.Any(d => !d.Id.StartsWith("PURE", StringComparison.Ordinal))) throw new InvalidOperationException(string.Join("\n", all));
    foreach (var (method, expected) in cases)
    {
        var owner = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == method);
        var hits = all.Where(d => d.Location.SourceTree == tree && owner.Span.Contains(d.Location.SourceSpan)).ToArray();
        if (expected == "clean" && hits.Length == 0)
        {
            Console.WriteLine($"PASS {scenario}, {method}, no diagnostic");
            continue;
        }
        if (hits.Length != 1 || hits[0].Id != expected)
            throw new InvalidOperationException($"{scenario} {method} expected {expected}: {string.Join("\n", all)}");
        Console.WriteLine($"PASS {scenario}, {method}, {expected}, {hits[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture)}");
    }
}
