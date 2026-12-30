"""Re-run both variants one declaration at a time when either simultaneous variant missed its site."""
from pathlib import Path
import sys

dst = Path(sys.argv[1])
file = dst / "Prevention.cs"
src = file.read_text()
src = 'using Microsoft.CodeAnalysis.Diagnostics;\n' + src
src = src[:src.index('        Func<Compilation')] + '''        DiagnosticAnalyzer analyzer)
    {
        var input = JsonSerializer.Deserialize<List<Row>>(File.ReadAllBytes(
            Environment.GetEnvironmentVariable("PROBES")!))!;
        var selected = input.Where(r => r.Project == project && r.Probes.Values.Any(p => !p.Exact))
            .ToDictionary(r => (r.File, r.Line, r.Column));
        if (selected.Count == 0) return;
        int found = 0;
        foreach (var m in methods)
        {
            var pos = m.Identifier.GetLocation().GetLineSpan().StartLinePosition;
            if (!selected.TryGetValue((m.SyntaxTree.FilePath, pos.Line + 1, pos.Character + 1), out var info)) continue;
            if (clean.GetSemanticModel(m.SyntaxTree).GetDeclaredSymbol(m)!.ToDisplayString() != info.Method ||
                (original.GetValueOrDefault(m)?.Id ?? "clean") != info.Original)
                throw new InvalidOperationException("Inconsistent input.");
            var item = info with { Probes = new() };
            rows.Add(item);
            foreach (var (name, site, statement) in Cases)
            {
                var body = m.Body!;
                var changed = m.WithBody(body.WithStatements(body.Statements.Insert(body.Statements.Count - 1,
                    ParseStatement(statement)))).WithAdditionalAnnotations(new SyntaxAnnotation("Probe"));
                var root = m.SyntaxTree.GetRoot().ReplaceNode(m, changed);
                var tree = m.SyntaxTree.WithRootAndOptions(root, m.SyntaxTree.Options);
                var modified = clean.ReplaceSyntaxTree(m.SyntaxTree, tree);
                var target = tree.GetRoot().GetAnnotatedNodes("Probe").Cast<MethodDeclarationSyntax>().Single();
                var expected = target.Body!.Statements[^2].DescendantNodes().Single(n => n.ToString() == site);
                var model = modified.GetSemanticModel(tree);
                if (model.GetDiagnostics(target.Span).Any(d => d.Severity == DiagnosticSeverity.Error))
                    throw new InvalidOperationException("Compiler error");
                var checks = modified.WithAnalyzers(System.Collections.Immutable.ImmutableArray.Create(analyzer));
                var all = await checks.GetAnalyzerSemanticDiagnosticsAsync(model, target.Span, CancellationToken.None);
                if (all.Any(d => d.Id is not ("PURE001" or "PURE002" or "PURE003")))
                    throw new InvalidOperationException("Analyzer error.");
                var d = all.SingleOrDefault(d => d.Location.SourceTree == tree && target.Span.Contains(d.Location.SourceSpan));
                bool exact = d is { Id: "PURE001", Severity: DiagnosticSeverity.Error } &&
                    d.Location.SourceSpan == expected.Span;
                item.Probes.Add(name, new(d?.Id ?? "clean", exact, exact ? null : d?.GetMessage()));
            }
            found++;
            if (found % 10 == 0) Console.WriteLine($"{project} isolated {found}/{selected.Count}");
        }
        if (found != selected.Count) throw new InvalidOperationException("Missing test.");
    }

''' + src[src.index('    public void Save()'):]
file.write_text(src)
program = dst / "Program.cs"
text = program.read_text().replace("diagnostics, changed => Inspect(changed));", "diagnostics, analyzer);")
assert text != program.read_text()
program.write_text(text)
