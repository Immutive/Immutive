using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

// One process per package. Observe the driver's independent declaration
// callbacks as well as Purity diagnostics inside and outside the request.
var dll = Assembly.LoadFrom(Path.GetFullPath(args.Single()));
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(dll.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var generator = (IIncrementalGenerator)Activator.CreateInstance(dll.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
const string clock = "System.Environment.TickCount";
var cases = new List<object>();
foreach (bool generated in new[] { true, false })
foreach (bool definitionGenerated in new[] { true, false })
foreach (bool implementationFirst in new[] { true, false })
{
    var definition = CSharpSyntaxTree.ParseText("""
        using Immutive.Purity;
        [assembly: PureByDefault]
        partial class Draft
        {
            public static partial int A { [Pure] get; }
            [Pure] public static partial int B { get; }
            public static partial int C { get; }
            public static partial int D { get; }
        }
        """, path: definitionGenerated ? "Draft.g.cs" : "Draft.cs");
    foreach (var edit in new[] { "initial", "clock", "restore" })
    {
        var text = $$"""
            partial class Draft
            {
                public static partial int A => {{(edit == "clock" ? clock : "1")}};
                public static partial int B { get => {{(edit == "clock" ? clock : "2")}}; }
                public static partial int C => {{(edit == "clock" ? clock : "3")}};
                [System.CodeDom.Compiler.GeneratedCode("tool", "1")]
                public static partial int D => {{clock}};
            }
            """;
        var implementation = CSharpSyntaxTree.ParseText(text, path: generated ? "Body.g.cs" : "Body.cs");
        var source = CSharpCompilation.Create("Split",
            implementationFirst ? [implementation, definition] : [definition, implementation], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(
            source, out var compilation, out var errors);
        if (!errors.IsEmpty || compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new Exception("Invalid split property fixture");
        var model = compilation.GetSemanticModel(implementation);
        var properties = implementation.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>().ToArray();
        var clocks = properties.Where(p => p.ToString().Contains(clock))
            .ToDictionary(p => p.Identifier.ValueText, p => p.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Single(n => n.ToString() == clock).Span);
        string Validate(ImmutableArray<Diagnostic> results)
        {
            var labels = new List<string>();
            foreach (var d in results.OrderBy(d => d.Location.SourceSpan.Start))
            {
                if (d.Id != "PURE001" || d.Severity != DiagnosticSeverity.Error || d.Location.SourceTree != implementation)
                    throw new Exception("Unexpected diagnostic " + d);
                labels.Add(clocks.Single(s => s.Value == d.Location.SourceSpan).Key);
            }
            return string.Concat(labels);
        }
        var observer = new Observer();
        var analysis = compilation.WithAnalyzers([analyzer, observer]);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try
        {
            await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, null, cancel.Token);
            throw new Exception("Expected cancellation");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        var live = Validate(await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None));
        var callbacks = observer.Counts();
        var declaration = Validate(await analysis.GetAnalyzerSemanticDiagnosticsAsync(
            compilation.GetSemanticModel(definition), null, CancellationToken.None));
        observer = new Observer();
        var build = Validate(await compilation.WithAnalyzers([analyzer, observer]).GetAnalyzerDiagnosticsAsync());
        var complete = observer.Counts();
        // Use a fresh analysis to avoid covering up a span regression with
        // cached results from the whole-tree request.
        TextSpan filter = properties[1].DescendantNodes().OfType<ArrowExpressionClauseSyntax>().Single().Expression.Span;
        var span = Validate(await compilation.WithAnalyzers([analyzer]).GetAnalyzerSemanticDiagnosticsAsync(
            model, filter, CancellationToken.None));
        cases.Add(new { generated, definitionGenerated, implementationFirst, edit, live, declaration, build, span, callbacks, complete });
    }
}
Console.WriteLine(JsonSerializer.Serialize(new
{
    roslyn = typeof(Compilation).Assembly.GetName().Version!.ToString(),
    runtime = Environment.Version.ToString(),
    cases
}));

// This observer only counts events in the test host. It is never shipped.
#pragma warning disable RS1001, RS2008
sealed class Observer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "TRACE001", "Probe", "Probe", "Probe", DiagnosticSeverity.Info, true);
    private int types;
    private int properties;
    public int[] Counts() => [types, properties];
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(start => start.RegisterSyntaxNodeAction(c =>
        {
            if (!c.Node.SyntaxTree.FilePath.StartsWith("Body.", StringComparison.Ordinal)) return;
            if (c.Node is PropertyDeclarationSyntax) Interlocked.Increment(ref properties);
            else Interlocked.Increment(ref types);
        }, SyntaxKind.ClassDeclaration, SyntaxKind.PropertyDeclaration));
    }
}
