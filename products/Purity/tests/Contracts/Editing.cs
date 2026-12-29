using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Editing
{
    // Keep every caller tree and the analyzer instance alive while only the
    // helper body changes. Compare document diagnostics with whole builds.
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var additional = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var model = CSharpSyntaxTree.ParseText("""
            using Immutive.Purity;
            [assembly: PureByDefault]
            public readonly record struct Line(int Quantity);
            """, path: "Line.cs");
        const string site = "Adjuster.Change(x.Quantity, delta)";
        var callers = Enumerable.Range(0, 16).Select(i => CSharpSyntaxTree.ParseText($$"""
            using System.Collections.Immutable;
            using System.Linq;
            static class Order{{i}}
            {
                public static ImmutableArray<Line> Adjust(ImmutableArray<Line> a, int delta) =>
                    a.IsDefaultOrEmpty ? ImmutableArray<Line>.Empty :
                    a.Where(x => x.Quantity > 0).Select(x => x with { Quantity = {{site}} }).ToImmutableArray();
            }
            """, path: $"Order{i}.cs")).ToArray();
        var input = CSharpCompilation.Create("Orders", callers.Append(model), framework.Concat(additional),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            input, out var output, out var errors);
        if (!errors.IsEmpty) throw new Exception($"Marker generation: {string.Join(", ", errors)}");

        SyntaxTree? helper = null;
        await Edit("n + delta");
        await Edit("n + Environment.TickCount", "PURE001", "Environment.TickCount");
        await Edit("Math.Sign(n)", "PURE003", "Math.Sign(n)");
        await Edit("n / delta", "PURE002", "n / delta");
        await Edit("n +", incomplete: true);
        await Edit("n + delta");
        Console.WriteLine("PASS Purity live edits (6 revisions, 16 unchanged callers)");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var analysis = output.WithAnalyzers(analyzers);
        try
        {
            await analysis.GetAnalyzerDiagnosticsAsync(canceled.Token);
            throw new Exception("Expected canceled analyzer request");
        }
        catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
        if (!(await analysis.GetAnalyzerDiagnosticsAsync()).IsEmpty)
            throw new Exception("Fresh diagnostics failed after cancellation");
        Console.WriteLine("PASS Purity cancellation and retry");

        async Task Edit(string expression, string? id = null, string? cause = null, bool incomplete = false)
        {
            var next = CSharpSyntaxTree.ParseText($$"""
                using System;
                static class Adjuster { public static int Change(int n, int delta) => {{expression}}; }
                """, path: "Adjuster.cs");
            output = helper == null ? output.AddSyntaxTrees(next) : output.ReplaceSyntaxTree(helper, next);
            helper = next;
            var compilerErrors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (compilerErrors.Any() != incomplete)
                throw new Exception($"Edit '{expression}': unexpected compiler state: {string.Join(", ", compilerErrors.AsEnumerable())}");

            var analysis = output.WithAnalyzers(analyzers);
            var live = await analysis.GetAnalyzerSemanticDiagnosticsAsync(
                output.GetSemanticModel(callers[0]), null, CancellationToken.None);
            var build = await analysis.GetAnalyzerDiagnosticsAsync();
            if (incomplete)
            {
                if (live.Concat(build).Any(d => !d.Id.StartsWith("PURE", StringComparison.Ordinal)))
                    throw new Exception($"Analyzer failure during edit: {string.Join(", ", live.Concat(build))}");
                return;
            }

            static string? Text(Location location) => location.SourceTree?.GetText().ToString(location.SourceSpan);
            bool Match(Diagnostic d, SyntaxTree tree) => d.Id == id && d.Location.SourceTree == tree &&
                d.Severity == (id == "PURE002" ? DiagnosticSeverity.Info : DiagnosticSeverity.Error) &&
                (tree == next ? Text(d.Location) == cause : Text(d.Location) == site &&
                    d.AdditionalLocations.Any(l => l.SourceTree == next && Text(l) == cause));

            if (id == null ? !live.IsEmpty || !build.IsEmpty :
                live.Length != 1 || !Match(live[0], callers[0]) || build.Length != callers.Length + 1 ||
                callers.Append(next).Any(tree => !build.Any(d => Match(d, tree))))
                throw new Exception($"Edit '{expression}': unexpected live/build results: {string.Join(", ", live.Concat(build))}");
        }
    }
}
