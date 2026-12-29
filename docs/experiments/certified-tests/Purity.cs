using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Immutive.Purity;

// Reuse #357 on projections. The product currently checks scalar results,
// so the tuple as a whole would be PURE003. Do not trust arbitrary callees.
internal static class Purity
{
    static readonly MetadataReference Core = MetadataReference.CreateFromFile(typeof(bool).Assembly.Location);

    public static Machine Bind(string source)
    {
        var machine = Closed.Compile(source);
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var step = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var ret = (ReturnStatementSyntax)step.Body!.Statements.Last();
        var tuple = (TupleExpressionSyntax)ret.Expression!;
        var next = (ObjectCreationExpressionSyntax)tuple.Arguments[0].Expression;
        foreach (var arg in next.ArgumentList!.Arguments.Append(tuple.Arguments[1]))
        {
            var scalar = step.ReplaceNode(ret, ret.WithExpression(arg.Expression))
                .WithReturnType(SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.BoolKeyword)));
            var diagnostic = Inspect(root.ReplaceNode(step, scalar));
            if (diagnostic != null) throw new InvalidDataException(diagnostic.ToString());
        }
        return machine;
    }

    static Diagnostic? Inspect(CompilationUnitSyntax tree, params MetadataReference[] extra)
    {
        var syntax = CSharpSyntaxTree.Create(tree);
        var compilation = CSharpCompilation.Create("Projection", [syntax], [Core, ..extra],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new InvalidDataException("Projection did not compile");
        var method = syntax.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var symbol = compilation.GetSemanticModel(syntax).GetDeclaredSymbol(method)!;
        return new Inspection(compilation, default).Check(symbol, method.Identifier.GetLocation());
    }

    public static void CheckBoundary(string reference)
    {
        // Same external signature and assembly name, different implementation.
        const string caller = "static class Order { public static bool Reply(bool x) => Provider.Read(x); }";
        foreach (var expr in new[] { "x", "!x" })
        {
            var tree = CSharpSyntaxTree.ParseText(
                $"public static class Provider {{ public static bool Read(bool x) => {expr}; }}");
            var external = CSharpCompilation.Create("External", [tree], [Core],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var bytes = new MemoryStream();
            if (!external.Emit(bytes).Success) throw new Exception("Invalid external fixture");
            var metadata = MetadataReference.CreateFromImage(bytes.ToArray());
            if (Inspect(SyntaxFactory.ParseCompilationUnit(caller), metadata)?.Id != "PURE003")
                throw new Exception("Unknown external body must stay unknown");
        }
        const string hidden = "static class Order { static bool flag; public static bool Reply() => flag; }";
        if (Inspect(SyntaxFactory.ParseCompilationUnit(hidden))?.Id != "PURE001" ||
            Inspect(SyntaxFactory.ParseCompilationUnit(reference))?.Id != "PURE003")
            throw new Exception("Unexpected Purity boundary");
        Console.WriteLine("Purity projections OK; hidden PURE001; external x/!x and whole tuple PURE003");
    }
}
