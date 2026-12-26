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
            using System.Collections.Immutable;
            [Immutable] sealed record Owner(int Id, ImmutableArray<Leaf> Items, Leaf Alias);
            [Immutable] sealed record Short(Leaf Head, Leaf Tail);
            [Immutable] sealed record Branch(ImmutableArray<int> Ids, ImmutableArray<Leaf> Rows, Leaf Alias);
            """, path: "Owner.cs");
        var leaf = CSharpSyntaxTree.ParseText("""
            using Immutive.Immutability;
            [Immutable] sealed record Leaf(Leaf? Next, int Id, int Samples);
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
            ("int", "", ""),
            ("int[]", "IMM001", "array int[]"),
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
            // Fresh syntax and generator, independent of the incremental compilation.
            var fresh = CSharpSyntaxTree.ParseText(leaf.GetText(), path: "Leaf.cs");
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                empty.AddSyntaxTrees(owner, fresh), out var rebuilt, out _);
            requests.Add(Verify(rebuilt.WithAnalyzers([analyzer]), fresh, id, suffix));
        }
        await Task.WhenAll(requests);

        // While editing, a misplaced marker must not add an IMM002 to the compiler error.
        var invalid = CSharpSyntaxTree.ParseText("using Immutive.Immutability; [Immutable] enum Choice { A }");
        driver.RunGeneratorsAndUpdateCompilation(empty.AddSyntaxTrees(invalid), out var misplaced, out _);
        if (!misplaced.GetDiagnostics().Any(d => d.Id == "CS0592") ||
            (await misplaced.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync()).Length != 0)
            throw new Exception("Unexpected analyzer result for a misplaced marker");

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
            if (diagnostics.Length != (id == "" ? 0 : 4))
                throw new Exception("Unexpected diagnostics after edit: " + string.Join(", ", diagnostics));
            if (id == "") return;
            foreach (var (tree, type, path) in new[]
            {
                (owner, "Owner", "Owner.Items<T>.Samples"), (owner, "Short", "Short.Head.Samples"),
                (owner, "Branch", "Branch.Rows<T>.Samples"), (edited, "Leaf", "Leaf.Samples"),
            })
            {
                var start = tree.GetText().ToString().IndexOf(type + "(", StringComparison.Ordinal);
                var diagnostic = diagnostics.Single(d => d.Location.SourceTree == tree &&
                    d.Location.SourceSpan == new TextSpan(start, type.Length));
                if (diagnostic.Id != id || diagnostic.Severity != DiagnosticSeverity.Warning ||
                    tree.GetText().ToString(diagnostic.Location.SourceSpan) != type ||
                    !diagnostic.GetMessage().EndsWith($" at {path} ({reason})", StringComparison.Ordinal))
                    throw new Exception(diagnostic.ToString());
            }
        }
    }
}
