using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Diagnostics;
using System.Reflection;

internal static class Cancellation
{
    public static async Task Check(Project template, DiagnosticAnalyzer analyzer)
    {
        const int size = 2048;
        var types = new[] { "int[]", "System.Lazy<int>", "int", "System.Collections.Immutable.ImmutableArray<int>" };
        var source = "using Immutive.Immutability;\n" + string.Join("\n", Enumerable.Range(0, size)
            .Select(i => $"[Immutable] sealed class M{i} {{ public {types[i % 4]} Samples {{ get; }} }}"));
        var tree = CSharpSyntaxTree.ParseText(source, path: "Batch.cs");
        using var cancel = new CancellationTokenSource();
        var trigger = new Trigger(analyzer.GetType().Assembly, cancel);
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithSyntaxTreeOptionsProvider(trigger);
        var input = CSharpCompilation.Create("Batch", [tree], template.MetadataReferences, options);
        var generator = template.AnalyzerReferences.Single().GetGenerators(LanguageNames.CSharp).Single();
        CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(input, out var compilation, out var errors);
        if (errors.Length != 0 || compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new Exception("Invalid model");
        var request = compilation.WithAnalyzers([analyzer]);
        trigger.Armed = true;
        try
        {
            var results = await request.GetAnalyzerDiagnosticsAsync(cancel.Token);
            throw new Exception($"Cancellation lost: {results.Length} results, {trigger.Count} active callbacks");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested && trigger.Count >= 128)
        {
            Console.WriteLine($"CANCELED models={size} trigger=128 active-package IMM001 filter callbacks");
        }
        trigger.Armed = false;

        // Retry the same host, then compare to a fresh host on the same compilation.
        var retry = Verify(await request.GetAnalyzerDiagnosticsAsync());
        var fresh = Verify(await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync());
        if (!retry.SequenceEqual(fresh)) throw new Exception("Diagnostic set differs after cancellation");
        Console.WriteLine($"PASS retry=fresh IMM001={size/4} IMM002={size/4} clean={size/2} exact spans, severity and messages");

        string[] Verify(IEnumerable<Diagnostic> diagnostics)
        {
            var rows = new string[size];
            foreach (var diagnostic in diagnostics)
            {
                var location = diagnostic.Location;
                var index = location.GetLineSpan().StartLinePosition.Line - 1;
                if (location.SourceTree != tree || index < 0 || index >= size || rows[index] != null ||
                    tree.GetText().ToString(location.SourceSpan) != $"M{index}" ||
                    diagnostic.Severity != DiagnosticSeverity.Warning)
                    throw new Exception(diagnostic.ToString());
                rows[index] = diagnostic.Id + " " + diagnostic.GetMessage();
            }
            for (var i = 0; i < size; ++i)
            {
                var expected = (i % 4) switch
                {
                    0 => $"IMM001 M{i} contains mutable state at M{i}.Samples (array int[])",
                    1 => $"IMM002 M{i} contains state whose immutability is unknown at M{i}.Samples (unverified type Lazy<int>)",
                    _ => null
                };
                if (rows[i] != expected) throw new Exception($"Unexpected M{i}: {rows[i]} expected {expected}");
            }
            return rows;
        }
    }

    // Diagnostic options are consulted synchronously inside ReportDiagnostic. Require
    // a live packaged analyzer frame so setup queries cannot trigger cancellation.
    sealed class Trigger(Assembly product, CancellationTokenSource cancel) : SyntaxTreeOptionsProvider
    {
        public volatile bool Armed;
        public int Count;
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) => GeneratedKind.Unknown;
        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = ReportDiagnostic.Default;
            return false;
        }

        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            if (Armed && diagnosticId == "IMM001" &&
                new StackTrace().GetFrames().Any(frame => frame.GetMethod()?.DeclaringType?.Assembly == product) &&
                Interlocked.Increment(ref Count) == 128)
                cancel.Cancel();
            severity = ReportDiagnostic.Default;
            return false;
        }
    }
}
