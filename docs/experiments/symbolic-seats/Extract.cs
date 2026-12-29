using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal sealed record Compiled(object Ir, Func<int, int, bool, (int Free, int Revision, bool Reply)> Step);

// The solver representation and the executable must come from the same closed tree.
// Only the core library and this fixed adapter participate in binding.
internal static class Extract
{
    static readonly MetadataReference Core = MetadataReference.CreateFromFile(typeof(int).Assembly.Location);
    static readonly CompilationUnitSyntax Schema = SyntaxFactory.ParseCompilationUnit("""
        public readonly record struct State(int Free, int Revision);
        public static class Workflow
        {
            public static (State Next, bool Reply) Step(State state, bool reserve) {}
        }
        """);
    static readonly SyntaxTree Bridge = CSharpSyntaxTree.ParseText("""
        public static class Bridge
        {
            public static (int, int, bool) Run(int free, int revision, bool reserve)
            {
                var (next, reply) = Workflow.Step(new State(free, revision), reserve);
                return (next.Free, next.Revision, reply);
            }
        }
        """);

    public static Compiled Bind(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = tree.GetCompilationUnitRoot();
        if (root.ContainsDiagnostics || root.ContainsDirectives ||
            root.Members is not [RecordDeclarationSyntax,
                ClassDeclarationSyntax { Members: [MethodDeclarationSyntax { Body: { } body }] }] ||
            !SyntaxFactory.AreEquivalent(root.ReplaceNode(body, SyntaxFactory.Block()), Schema))
            throw new InvalidDataException("Expected the fixed State and Workflow.Step declarations without directives.");

        var compilation = CSharpCompilation.Create("SeatStep", [tree, Bridge], [Core],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, checkOverflow: false, deterministic: true));
        var ir = Lower(body, compilation.GetSemanticModel(tree));
        using var bytes = new MemoryStream();
        var output = compilation.Emit(bytes);
        if (!output.Success)
            throw new InvalidDataException(output.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error).ToString());

        bytes.Position = 0;
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            var type = context.LoadFromStream(bytes).GetType("Bridge", throwOnError: true)!;
            return new(ir, type.GetMethod("Run")!.CreateDelegate<Func<int, int, bool, (int, int, bool)>>());
        }
        finally { context.Unload(); } // Collectible after the last use of the delegate.
    }

    static object Lower(BlockSyntax body, SemanticModel model)
    {
        var locals = new List<object[]>();
        var names = new HashSet<string>(StringComparer.Ordinal) { "reserve" };
        foreach (var statement in body.Statements.SkipLast(1))
        {
            if (statement is not LocalDeclarationStatementSyntax
                {
                    Modifiers.Count: 0, AwaitKeyword.RawKind: 0, UsingKeyword.RawKind: 0,
                    AttributeLists.Count: 0, Declaration:
                    {
                        Type: PredefinedTypeSyntax { Keyword.Text: "bool" or "int" },
                        Variables: [{ Initializer.Value: var value, ArgumentList: null } local]
                    }
                })
                throw new InvalidDataException("Expected one initialized int or bool local per statement.");
            string name = local.Identifier.Text;
            object init = Expr(value);
            if (name is "Free" or "Revision" or "state" || !names.Add(name) ||
                name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                throw new InvalidDataException("Local names must be plain ASCII and distinct from inputs.");
            locals.Add([name, init]);
        }

        if (body.Statements.LastOrDefault() is not ReturnStatementSyntax
            {
                AttributeLists.Count: 0, Expression: TupleExpressionSyntax { Arguments: [var next, var reply] }
            } || !Plain(next) || !Plain(reply) || next.Expression is not ObjectCreationExpressionSyntax
            {
                Type: IdentifierNameSyntax { Identifier.Text: "State" }, Initializer: null,
                ArgumentList.Arguments: [var free, var revision]
            } || !Plain(free) || !Plain(revision))
            throw new InvalidDataException("Return (new State(free, revision), reply) with positional arguments.");
        return new { locals, result = new[] { Expr(free.Expression), Expr(revision.Expression), Expr(reply.Expression) } };

        static bool Plain(ArgumentSyntax a) => a.NameColon is null && a.RefKindKeyword.RawKind == 0;

        object Expr(ExpressionSyntax e, bool check = false)
        {
            var info = model.GetTypeInfo(e);
            var type = info.Type?.SpecialType;
            if (type is not (SpecialType.System_Int32 or SpecialType.System_Boolean) ||
                type != info.ConvertedType?.SpecialType)
                throw new InvalidDataException("Only int and bool with identity conversions are supported.");
            switch (e)
            {
                case LiteralExpressionSyntax { Token.Value: int i }:
                    return i;
                case LiteralExpressionSyntax l when l.IsKind(SyntaxKind.TrueLiteralExpression) ||
                                                    l.IsKind(SyntaxKind.FalseLiteralExpression):
                    return l.IsKind(SyntaxKind.TrueLiteralExpression);
                case IdentifierNameSyntax id when names.Contains(id.Identifier.Text):
                    return id.Identifier.Text;
                case MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "state" },
                    Name: IdentifierNameSyntax field } access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression)
                    && field.Identifier.Text is "Free" or "Revision":
                    return field.Identifier.Text;
                case MemberAccessExpressionSyntax { Expression: PredefinedTypeSyntax { Keyword.Text: "int" },
                    Name: IdentifierNameSyntax constant } when constant.Identifier.Text is "MinValue" or "MaxValue":
                    return constant.Identifier.Text == "MinValue" ? int.MinValue : int.MaxValue;
                case ParenthesizedExpressionSyntax p:
                    return Expr(p.Expression, check);
                case CheckedExpressionSyntax c:
                    return Expr(c.Expression, c.IsKind(SyntaxKind.CheckedExpression));
                case ConditionalExpressionSyntax c:
                    return new object[] { "?:", Expr(c.Condition, check), Expr(c.WhenTrue, check), Expr(c.WhenFalse, check) };
                case PrefixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.LogicalNotExpression):
                    return new object[] { "!", Expr(p.Operand, check) };
                case PrefixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.UnaryMinusExpression):
                    // Special C# decimal literal: -2147483648 has type int despite the unsigned token.
                    if (p.Operand is LiteralExpressionSyntax { Token.Value: 2147483648u } &&
                        model.GetConstantValue(p).Value is int.MinValue) return int.MinValue;
                    return new object[] { check ? "checkedneg" : "neg", Expr(p.Operand, check) };
                case BinaryExpressionSyntax b when b.OperatorToken.Text is
                    "+" or "-" or "/" or "%" or "<" or "<=" or ">" or ">=" or "==" or "!=" or "&&" or "||" ||
                    (b.OperatorToken.Text == "&" && type == SpecialType.System_Int32):
                    string op = b.OperatorToken.Text;
                    if (check && op is "+" or "-") op = "checked" + op;
                    return new object[] { op, Expr(b.Left, check), Expr(b.Right, check) };
                default:
                    throw new InvalidDataException($"Unsupported expression at {e.GetLocation().GetLineSpan().StartLinePosition}.");
            }
        }
    }
}
