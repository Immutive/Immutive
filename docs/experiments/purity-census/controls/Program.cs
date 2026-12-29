using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

// Inspect the newly verified bodies in separate small classes. Use the full
// field census to determine whether the original containing types also pass.
if (args.Length != 2) throw new ArgumentException("Supply an Immutive checkout and a trusted beta.4 package.");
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
const string sv = "StructuralView/src/StructuralView/";
const string vc = "ValueCollections/src/Immutive.ValueCollections/Compatibility.cs";
var tests = new[]
{
    Read(sv + "Definitions.Metadata.cs", "StructureFieldContract", "Validate"),
    Read(sv + "StructureDefinitionSnapshot.cs", "StructureDefinitionSnapshot", "ValidateText"),
    Read(sv + "Engine/Runtime/TypedScalarSequence.cs", "TypedScalarSequence", "IsPureDefaultType"),
    Read(vc, "Guard", "NotNull"), Read(vc, "Guard", "NotNegative"), Read(vc, "Guard", "NotGreaterThan")
};
var requireText = Read(sv + "Engine/FieldSelectionSnapshot.cs", "FieldSelectionSnapshot", "RequireText");
var options = new CSharpParseOptions(LanguageVersion.CSharp14);
string wrapper = """
    using System;
    using System.Diagnostics.CodeAnalysis;
    using E = Engine;
    [assembly: Immutive.Purity.PureByDefault]
    static class Probe { public static int Value; public static int Indirect() => Value; }
    namespace Engine { static class FieldSelectionSnapshot {
    """ + requireText + "\n} }\n";
Console.WriteLine(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
int count = 0;
foreach (var test in tests)
{
    await Run(test, null);
    foreach (string expression in new[] { "Environment.TickCount", "Guid.NewGuid()", "Probe.Value", "Probe.Indirect()" })
    {
        await Run(test, expression);
        count++;
    }
    await Run(test, null);
    Console.WriteLine($"PASS {test.Identifier} original, four effects and restoration");
}
if (count != 24) throw new InvalidOperationException();
Console.WriteLine("PASS 24 injected effects at exact spans across the six extracted methods");

MethodDeclarationSyntax Read(string path, string type, string method)
{
    var source = File.ReadAllText(Path.Combine(args[0], "products", path));
    return CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>()
        .Single(c => c.Identifier.ValueText == type && c.Members.OfType<MethodDeclarationSyntax>()
            .Any(m => m.Identifier.ValueText == method))
        .Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == method);
}

async Task Run(MethodDeclarationSyntax original, string? effect)
{
    bool generic = original.Identifier.ValueText == "IsPureDefaultType";
    var method = original;
    if (effect != null)
    {
        var body = original.Body ?? Block(ReturnStatement(original.ExpressionBody!.Expression));
        var injection = ParseStatement($"if ({effect} == {(effect == "Guid.NewGuid()" ? "Guid.Empty" : "0")}) throw new InvalidOperationException();");
        method = original.WithExpressionBody(null).WithSemicolonToken(default)
            .WithBody(body.WithStatements(body.Statements.Insert(0, injection)));
    }
    var tree = CSharpSyntaxTree.ParseText(wrapper + "class Target" + (generic ? "<T>" : "") + " {\n" +
        method.NormalizeWhitespace() + "\n}", options, "Case.cs");
    var member = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Last();
    var compilation = CSharpCompilation.Create("Extract", [tree], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    CSharpGeneratorDriver.Create([marker.AsSourceGenerator()], parseOptions: options)
        .RunGeneratorsAndUpdateCompilation(compilation, out var bound, out var generatorIssues);
    var errors = bound.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generatorIssues).ToArray();
    if (errors.Length > 0) throw new InvalidOperationException(string.Join("\n", errors));
    var all = await bound.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    if (all.Any(d => !d.Id.StartsWith("PURE", StringComparison.Ordinal))) throw new InvalidOperationException(string.Join("\n", all));
    var hits = all.Where(d => d.Location.SourceTree == tree && member.Span.Contains(d.Location.SourceSpan)).ToArray();
    bool ok = effect == null ? generic ? hits.Length == 0 : hits is [{ Id: "PURE002", Severity: DiagnosticSeverity.Info }]
        : hits is [{ Id: "PURE001", Severity: DiagnosticSeverity.Error }] &&
          hits[0].Location.SourceSpan == member.Body!.Statements[0].DescendantNodes().Single(n => n.ToString() == effect).Span;
    if (!ok) throw new InvalidOperationException($"{original.Identifier} {effect}: {string.Join("\n", hits)}");
}

// Apply the producer's real opt-in marker to one extracted record. The
// Immutability generator supplies the declarations, Purity checks storage.
var model = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(args[0], "products", sv,
    "Definitions.Metadata.cs"))).GetRoot().DescendantNodes().OfType<RecordDeclarationSyntax>()
    .Single(t => t.Identifier.Text == "StructureFieldContract").ToString();
await CheckModel(model, "PURE003");
const string optIn = "[Immutive.Immutability.Immutable]\n";
await CheckModel(optIn + model, "PURE002");
await CheckModel(optIn + model.Replace("Validate(unitId);", "var tick = System.Environment.TickCount; Validate(unitId);"), "PURE001");
await CheckModel(optIn + model, "PURE002");
await CheckModel(model, "PURE003");

async Task CheckModel(string source, string expected)
{
    var tree = CSharpSyntaxTree.ParseText("using System; [assembly: Immutive.Purity.PureByDefault]\n" + source,
        options, "Model.cs");
    var compilation = CSharpCompilation.Create("Extract", [tree], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    CSharpGeneratorDriver.Create([marker.AsSourceGenerator(), new Immutive.Immutability.MarkerGenerator().AsSourceGenerator()],
        parseOptions: options).RunGeneratorsAndUpdateCompilation(compilation, out var bound, out var generated);
    var errors = bound.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
    if (errors.Length > 0) throw new InvalidOperationException(string.Join("\n", errors));
    var all = await bound.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    var owner = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
        .Single(m => m.Identifier.Text == "WithComparison");
    var hits = all.Where(d => d.Location.SourceTree == tree && owner.Span.Contains(d.Location.SourceSpan)).ToArray();
    if (hits.Length != 1 || hits[0].Id != expected || all.Any(d => !d.Id.StartsWith("PURE", StringComparison.Ordinal)))
        throw new InvalidOperationException($"{expected} on WithComparison: {string.Join("\n", all)}");
    Console.WriteLine($"PASS WithComparison {expected} {hits[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture)}");
}
