using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System.Text;
using System.Text.RegularExpressions;

// .calc is a closed language with C# syntax. Every value is an unchecked Int32.
// No CompilationProvider, no global names and no binding against a consumer.
[Generator]
public sealed class IslandGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Invalid = new("ISL001", "Invalid standalone computation",
        "{0}", "Island", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider.Where(f => f.Path.EndsWith(".calc", StringComparison.Ordinal));
        // Only names are shared. Duplicate basenames in different directories must not
        // reach AddSource with the same hint. Never combine file bodies into one list.
        var duplicates = files.Select(static (file, _) => Path.GetFileNameWithoutExtension(file.Path))
            .Collect().Select(static (names, _) => names.GroupBy(n => n, StringComparer.Ordinal)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal));
        var plans = files.Select(static (file, ct) => new Input(file.Path, file.GetText(ct)?.ToString()))
            .WithTrackingName("Read")
            .Select(static (file, ct) => Analyze(file, ct)).WithTrackingName("Analyze");
        var results = plans.Combine(duplicates).Select(static (pair, _) =>
            pair.Right.Contains(pair.Left.Name)
                ? new Result(pair.Left.Name, null, Diagnostic.Create(Invalid, Location.None,
                    $"Duplicate computation name {pair.Left.Name}."))
                : pair.Left);
        context.RegisterSourceOutput(results, static (ctx, result) =>
        {
            if (result.Error != null) ctx.ReportDiagnostic(result.Error);
            else ctx.AddSource(result.Name + ".g.cs", result.Source!);
        });
    }

    private sealed record Input(string Path, string? Text);
    private sealed record Result(string Name, string? Source, Diagnostic? Error);

    private static Result Analyze(Input file, CancellationToken ct)
    {
        var name = Path.GetFileNameWithoutExtension(file.Path);
        if (file.Text == null || !Regex.IsMatch(name, @"\ACalc[0-9]+\z"))
            return new(name, null, Diagnostic.Create(Invalid, Location.None, "Expected CalcN.calc"));
        var text = SourceText.From(file.Text, Encoding.UTF8);
        var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.CSharp12),
            file.Path, cancellationToken: ct);
        var root = tree.GetCompilationUnitRoot(ct);
        Result Fail(SyntaxNode node, string reason) => new(name, null, Diagnostic.Create(Invalid,
            Location.Create(file.Path, node.Span, text.Lines.GetLinePositionSpan(node.Span)), reason));
        if (root.ContainsDiagnostics || root.ContainsDirectives ||
            root.Members is not [ClassDeclarationSyntax { Members.Count: > 0 } owner])
            return Fail(root, "One static class without directives expected.");

        // Validate the entire envelope against fixed signatures. The bodies are checked below.
        var schema = new StringBuilder($"internal static class {name} {{");
        var output = new StringBuilder($"namespace Closed {{ internal static class {name} {{ public static int Run(int x) {{");
        Dictionary<string, int> scope = new(StringComparer.Ordinal);
        foreach (var member in owner.Members)
        {
            ct.ThrowIfCancellationRequested();
            int id = scope.Count;
            if (member is not MethodDeclarationSyntax { ExpressionBody.Expression: { } expression })
                return Fail(member, "Expected an expression-bodied function.");
            schema.AppendLine($"public static int F{id}(int x) => {expression};");
            string? Bind(ExpressionSyntax e) => e switch
            {
                IdentifierNameSyntax { Identifier.Text: "x" } => "x",
                LiteralExpressionSyntax { Token.Value: int n } => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ParenthesizedExpressionSyntax p => Bind(p.Expression),
                BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) &&
                    Bind(b.Left) is { } a && Bind(b.Right) is { } d => $"({a}+{d})",
                InvocationExpressionSyntax { Expression: IdentifierNameSyntax f,
                    ArgumentList.Arguments: [{ NameColon: null, RefKindKeyword.RawKind: 0,
                        Expression: IdentifierNameSyntax { Identifier.Text: "x" } }] }
                        when scope.TryGetValue(f.Identifier.Text, out int previous) => $"v{previous}",
                _ => null
            };
            if (Bind(expression) is not { } value)
                return Fail(expression, "Only x, Int32 literals, + and earlier formulas on x are allowed.");
            scope.Add($"F{id}", id);
            output.AppendLine($"int v{id} = unchecked({value});");
        }
        schema.AppendLine("}");
        if (!SyntaxFactory.AreEquivalent(root, SyntaxFactory.ParseCompilationUnit(schema.ToString())))
            return Fail(root, "Use internal static class CalcN and public static int F0(int x), F1, ... in order.");
        return new(name, output.AppendLine($"return v{scope.Count - 1}; }} }} }}").ToString(), null);
    }
}
