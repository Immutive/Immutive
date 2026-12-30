using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

// Use only with the instrumented copy described in README.ja.md.
var dll = Assembly.LoadFrom(Path.GetFullPath(args.Single()));
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(dll.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var generator = (IIncrementalGenerator)Activator.CreateInstance(dll.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
const string clock = "System.Environment.TickCount";
var count = dll.GetType("Immutive.Purity.Inspection", true)!
    .GetField("RootCalls", BindingFlags.NonPublic | BindingFlags.Static)!;
foreach (var kind in new[] { "class", "interface", "struct", "record", "record struct" })
{
    var definitions = string.Join("\n", Enumerable.Range(0, 128).Select(i => $"[Pure] public static partial int A{i} {{ get; }}"));
    var bodies = string.Join("\n", Enumerable.Range(0, 128).Select(i => $"public static partial int A{i} => {clock};"));
    var head = CSharpSyntaxTree.ParseText($$"""
        using Immutive.Purity;
        partial {{kind}} Model
        {
            {{definitions}}
            [Pure] public partial int this[int index] { get; }
            [Impure] public static partial int B { get; }
        }
        """, path: "Model.cs");
    var body = CSharpSyntaxTree.ParseText($$"""
        partial {{kind}} Model
        {
            {{bodies}}
            public partial int this[int index] => {{clock}};
            public static partial int B => {{clock}};
        }
        """, path: "Body.g.cs");
    var src = CSharpCompilation.Create("Split", [head, body], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(src, out var c, out var errors);
    if (!errors.IsEmpty || c.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new Exception($"Invalid {kind} fixture");
    var props = body.GetRoot().DescendantNodes().OfType<BasePropertyDeclarationSyntax>().ToArray();
    var span = props[87].DescendantNodes().OfType<ArrowExpressionClauseSyntax>().Single().Expression.Span;
    var index = props[128].DescendantNodes().OfType<ArrowExpressionClauseSyntax>().Single().Expression.Span;
    var model = c.GetSemanticModel(body);
    foreach (var mode in new[] { "declaration", "property", "index", "doc", "all" })
    {
        count.SetValue(null, 0);
        var a = c.WithAnalyzers([analyzer]);
        var result = mode switch
        {
            "declaration" => await a.GetAnalyzerSemanticDiagnosticsAsync(c.GetSemanticModel(head), null, CancellationToken.None),
            "property" => await a.GetAnalyzerSemanticDiagnosticsAsync(model, span, CancellationToken.None),
            "index" => await a.GetAnalyzerSemanticDiagnosticsAsync(model, index, CancellationToken.None),
            "doc" => await a.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None),
            _ => await a.GetAnalyzerDiagnosticsAsync()
        };
        int expected = mode switch { "declaration" => 0, "property" or "index" => 1, _ => 129 };
        int calls = (int)count.GetValue(null)!;
        if (calls != expected || result.Length != expected ||
            result.Any(d => d.Location.SourceTree != body ||
                d.Id != (kind == "interface" && d.Location.SourceSpan.IntersectsWith(props[128].Span) ? "PURE003" : "PURE001")))
            throw new Exception($"{kind} {mode}: calls={calls}, diagnostics={string.Join(", ", result)}");
        Console.WriteLine($"{kind} {mode} {calls}");
    }
}
