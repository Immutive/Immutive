using Immutive.Immutability;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

internal static class EditingContracts
{
    // The owner tree is unchanged between edits. Each compilation must report its own path,
    // including when the IDE cancels a request and asks again on the same analyzer instance.
    internal static async Task Check(CSharpCompilation empty, ImmutabilityAnalyzer analyzer)
    {
        var owner = CSharpSyntaxTree.ParseText("""
            using Immutive.Immutability;
            [Immutable] sealed record Owner(System.Collections.Immutable.ImmutableArray<Leaf> Items);
            """, path: "Owner.cs");
        var leaf = CSharpSyntaxTree.ParseText("""
            using Immutive.Immutability;
            [Immutable] sealed record Leaf(int Samples);
            """, path: "Leaf.cs");
        var compilation = empty.AddSyntaxTrees(owner, leaf);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new MarkerGenerator());
        var requests = new List<Task>();
        string previous = "int";
        foreach (var (replacement, id, suffix) in new[]
        {
            ("int[]", "IMM001", "array int[]"),
            ("System.Lazy<int>", "IMM002", "unverified type Lazy<int>"),
            ("System.Collections.Immutable.ImmutableArray<int>", "", ""),
        })
        {
            var text = leaf.GetText();
            var start = text.ToString().IndexOf(previous + " Samples", StringComparison.Ordinal);
            var edited = leaf.WithChangedText(text.WithChanges(new TextChange(new TextSpan(start, previous.Length), replacement)));
            compilation = compilation.ReplaceSyntaxTree(leaf, edited);
            leaf = edited;
            previous = replacement;
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            if (output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new Exception("Invalid edited model");
            requests.Add(Verify(output.WithAnalyzers([analyzer]), leaf, id, suffix));
        }
        await Task.WhenAll(requests);

        async Task Verify(CompilationWithAnalyzers analysis, SyntaxTree edited, string id, string reason)
        {
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            try
            {
                await analysis.GetAnalyzerDiagnosticsAsync(canceled.Token);
                throw new Exception("Canceled request returned a result");
            }
            catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }

            var diagnostics = await analysis.GetAnalyzerDiagnosticsAsync();
            if (diagnostics.Length != (id == "" ? 0 : 2))
                throw new Exception("Unexpected diagnostics after edit: " + string.Join(", ", diagnostics));
            if (id == "") return;
            foreach (var tree in new[] { owner, edited })
            {
                var diagnostic = diagnostics.Single(d => d.Location.SourceTree == tree);
                var type = tree == owner ? "Owner" : "Leaf";
                var path = tree == owner ? "Owner.Items<T>.Samples" : "Leaf.Samples";
                if (diagnostic.Id != id || diagnostic.Severity != DiagnosticSeverity.Warning ||
                    tree.GetText().ToString(diagnostic.Location.SourceSpan) != type ||
                    !diagnostic.GetMessage().EndsWith($" at {path} ({reason})", StringComparison.Ordinal))
                    throw new Exception(diagnostic.ToString());
            }
        }
    }
}
