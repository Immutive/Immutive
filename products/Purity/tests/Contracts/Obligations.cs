using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Obligations
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var tree = CSharpSyntaxTree.ParseText("""
            using Immutive.Purity;
            public class Buffer
            {
                static Buffer() { }
                [Pure] public virtual object Convert(int[] left, ref int right) => left;
                [Pure] public static int Current() => System.Environment.TickCount;
            }
            public static class Rules
            {
                [Pure] public static int Inc(int n) => n + 1;
                [Pure] public static int Divide(int n) => 9 / n;
                [Pure] public static int Sum(int x, int y) => x + y;
                [Pure] public static int Sum(int x) => System.Environment.TickCount;
                [Pure] public static int Both(int n) => Sum(n, n) + Sum(n);
            }
            """);
        var input = CSharpCompilation.Create("Obligations", [tree], framework,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            input, out var output, out var generation);
        if (!generation.IsEmpty || output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new Exception("Invalid multiple obligation test");
        var normal = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
        var detailed = await output.WithAnalyzers(analyzers, new AnalyzerOptions([], new ExplainOptions()))
            .GetAnalyzerDiagnosticsAsync();
        static string Key(Diagnostic d) => $"{d.Id} {d.Severity} {d.Location.SourceSpan} {d.GetMessage()}";
        if (!normal.Select(Key).Order().SequenceEqual(detailed.Select(Key).Order()) ||
            normal.Any(d => d.Properties.Count > 0) || normal.Count(d => d.Id == "PURE001") != 3 ||
            normal.Count(d => d.Id == "PURE002") != 1 || normal.Count(d => d.Id == "PURE003") != 1 ||
            normal.Length != 5 || detailed.Any(d => d.Id != "PURE003" && d.Properties.Count > 0))
            throw new Exception("Detailed analysis changed primary diagnostics: " + string.Join(", ", normal));
        var finding = detailed.Single(d => d.Id == "PURE003");
        if (!finding.Properties.TryGetValue("Immutive.Purity.Blockers", out var observed) ||
            observed != "initializer;dispatch;parameter:0;ref:1;receiver;result")
            throw new Exception($"Expected all six declaration obstacles, got '{observed}'");
        Console.WriteLine("PASS independent declaration obstacles, unchanged diagnostic locations, overload isolation");
    }
}
