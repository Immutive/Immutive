using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

// Calendar time, nondeterminism, state change, output, and one call through
// a helper. Bind each variant as a separate compilation; never run a mutant.
internal sealed class Prevention(string destination)
{
    private static readonly (string Name, string Site, string Statement)[] Cases =
    [
        ("clock", "global::System.Environment.TickCount",
            "if (global::System.Environment.TickCount == 0) throw new global::System.InvalidOperationException();"),
        ("guid", "global::System.Guid.NewGuid()",
            "if (global::System.Guid.NewGuid() == global::System.Guid.Empty) throw new global::System.InvalidOperationException();"),
        ("write", "global::EffectProbe.Data", "global::EffectProbe.Data = 42;"),
        ("output", "global::System.Console.WriteLine(1)", "global::System.Console.WriteLine(1);"),
        ("helper", "global::EffectProbe.Indirect()",
            "if (global::EffectProbe.Indirect() == 0) throw new global::System.InvalidOperationException();")
    ];
    private sealed record Outcome(string Diagnostic, bool Exact, string? Other);
    private sealed record Row(string Project, string File, int Line, int Column, string Method, string Original,
        Dictionary<string, Outcome> Probes);
    private readonly List<Row> rows = [];

    public async Task Run(string project, Compilation clean, MethodDeclarationSyntax[] methods,
        Dictionary<MethodDeclarationSyntax, Diagnostic> original,
        Func<Compilation, Task<Dictionary<MethodDeclarationSyntax, Diagnostic>>> inspect)
    {
        var helper = CSharpSyntaxTree.ParseText(
            "internal static class EffectProbe { public static int Data; public static int Indirect() => Data; }",
            (CSharpParseOptions)methods.First().SyntaxTree.Options, "EffectProbe.cs");
        var entries = methods.Select(m =>
        {
            var start = m.Identifier.GetLocation().GetLineSpan().StartLinePosition;
            var symbol = clean.GetSemanticModel(m.SyntaxTree).GetDeclaredSymbol(m)!;
            return (Method: m, symbol.ReturnsVoid, Row: new Row(project, m.SyntaxTree.FilePath, start.Line + 1,
                start.Character + 1, symbol.ToDisplayString(), original.GetValueOrDefault(m)?.Id ?? "clean", new()));
        }).ToArray();
        rows.AddRange(entries.Select(x => x.Row));
        foreach (var (name, site, statement) in Cases)
        {
            var changed = clean.AddSyntaxTrees(helper);
            var modified = new List<(Row Row, MethodDeclarationSyntax Probe)>();
            foreach (var group in entries.GroupBy(e => e.Method.SyntaxTree))
            {
                var batch = group.ToArray();
                var lookup = batch.ToDictionary(e => e.Method);
                var rewrite = group.Key.GetRoot().ReplaceNodes(lookup.Keys, (m, _) =>
                {
                    var body = m.Body ?? Block(m.ExpressionBody!.Expression switch
                    {
                        ThrowExpressionSyntax error => ThrowStatement(error.Expression),
                        var expr when lookup[m].ReturnsVoid => ExpressionStatement(expr),
                        var expr => ReturnStatement(expr)
                    });
                    return m.WithBody(body.WithStatements(body.Statements.Insert(0, ParseStatement(statement))))
                        .WithExpressionBody(null).WithSemicolonToken(default)
                        .WithAdditionalAnnotations(new SyntaxAnnotation("Probe"));
                });
                var tree = group.Key.WithRootAndOptions(rewrite, group.Key.Options);
                changed = changed.ReplaceSyntaxTree(group.Key, tree);
                var probes = tree.GetRoot().GetAnnotatedNodes("Probe").Cast<MethodDeclarationSyntax>().ToArray();
                if (probes.Length != batch.Length) throw new InvalidOperationException("Changed method count.");
                for (int i = 0; i < batch.Length; ++i)
                {
                    if (batch[i].Method.Identifier.ValueText != probes[i].Identifier.ValueText)
                        throw new InvalidOperationException("Changed method order.");
                    modified.Add((batch[i].Row, probes[i]));
                }
            }
            var results = await inspect(changed); // Reject compiler errors and analyzer failures.
            foreach (var (row, m) in modified)
            {
                var expected = m.Body!.Statements[0].DescendantNodes().Single(n => n.ToString() == site);
                var d = results.GetValueOrDefault(m);
                bool exact = d is { Id: "PURE001", Severity: DiagnosticSeverity.Error } &&
                    d.Location.SourceTree == m.SyntaxTree && d.Location.SourceSpan == expected.Span;
                row.Probes.Add(name, new(d?.Id ?? "clean", exact,
                    !exact && d?.Id == "PURE001" ? d.GetMessage() : null));
            }
            Console.WriteLine($"{project} {name} exact={entries.Count(x => x.Row.Probes[name].Exact)}/{entries.Length}");
        }
    }

    public void Save()
    {
        if (rows.Count == 0 || rows.Any(r => r.Probes.Count != Cases.Length))
            throw new InvalidOperationException("Incomplete probe results.");
        using var file = File.Open(destination, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, rows);
    }
}
