using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;

internal static class Fixes
{
    public static async Task Run(PortableExecutableReference[] references, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        using var workspace = new AdhocWorkspace();
        var template = workspace.AddProject("Prices", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddMetadataReferences(references);
        var provider = new WidenBeforeArithmeticFix();
        if (provider.GetFixAllProvider() != null) throw new Exception("Widening needs individual review");
        foreach (var op in new[] { "*", "+", "-" })
            await Check($"checked((long)(p /* left */ {op} q))", true);
        await Check("checked(p * q)", false);
        await Check("checked((long)(p / q))", false);
        await Check("checked((long)(p * (long)q * q))", false);
        await Check("checked((long)(q + (p * q)))", true, nested: true);
        Console.WriteLine("PASS Purity code actions (7 documents)");

        async Task<ImmutableArray<Diagnostic>> Analyze(Document document)
        {
            var input = (await document.Project.GetCompilationAsync())!;
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input,
                out var output, out var generatorErrors);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generatorErrors);
            if (errors.Any()) throw new Exception(string.Join(", ", errors));
            return await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
        }

        async Task Check(string expression, bool offered, bool nested = false)
        {
            var code = "using Immutive.Purity; static class Rules { [Pure] static long Cost(int p, int q) => " + expression + "; }";
            var doc = template.AddDocument("Rule.cs", code);
            var diagnostic = (await Analyze(doc)).Single();
            if (diagnostic.Id != "PURE002") throw new Exception($"Wrong diagnosis {diagnostic}");
            var actions = new List<CodeAction>();
            await provider.RegisterCodeFixesAsync(new CodeFixContext(doc, diagnostic,
                (action, _) => actions.Add(action), CancellationToken.None));
            if (actions.Count != (offered ? 1 : 0)) throw new Exception($"Unexpected fix for {expression}");
            if (!offered) return;
            var change = (await actions.Single().GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>().Single();
            var updated = change.ChangedSolution.GetDocument(doc.Id)!;
            var actual = (await updated.GetTextAsync()).ToString();
            if (actual != code.Replace(nested ? "(q +" : "(p /*", nested ? "((long)(q) +" : "((long)(p) /*"))
                throw new Exception($"Unexpected edit {actual}");
            var remaining = await Analyze(updated);
            if (nested ? remaining.Length != 1 || remaining[0].Id != "PURE002" : !remaining.IsEmpty)
                throw new Exception($"Expected to remove only the selected risk in {actual}: {string.Join(", ", remaining)}");
        }
    }
}
