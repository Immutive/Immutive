using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal sealed record Machine(int Bits, Func<int, bool, (int Next, bool Reply)> Step);

// A closed source fragment for this experiment. The sole persistent value is State.
// The compiler receives the same checked tree, one fixed bridge and the core library.
internal static class Closed
{
    static readonly MetadataReference Core = MetadataReference.CreateFromFile(typeof(bool).Assembly.Location);

    public static Machine Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = tree.GetCompilationUnitRoot();
        if (root.ContainsDiagnostics || root.ContainsDirectives || root.Members is not
            [RecordDeclarationSyntax { ParameterList: { } slots },
             ClassDeclarationSyntax { Members: [MethodDeclarationSyntax { Body: { } body,
                 ParameterList.Parameters: [_, var command] }] }])
            throw new InvalidDataException("Expected two declarations, no directives and a Step body.");

        string[] fields = slots.Parameters.Select(p => Name(p.Identifier)).ToArray();
        if (fields.Length is < 1 or > 10 || fields.Any(x => !char.IsAsciiLetterUpper(x[0])))
            throw new InvalidDataException("Use 1 to 10 positional Boolean fields with uppercase initials.");

        string input = Name(command.Identifier);
        string parameters = string.Join(", ", fields.Select(f => "bool " + f));
        var schema = SyntaxFactory.ParseCompilationUnit($$"""
            public readonly record struct State({{parameters}});
            public static class Workflow
            {
                public static (State Next, bool Reply) Step(State state, bool {{input}}) {}
            }
            """);
        if (!SyntaxFactory.AreEquivalent(root.ReplaceNode(body, SyntaxFactory.Block()), schema))
            throw new InvalidDataException("The State or Workflow declaration does not match the supported shape.");

        CheckBody(body, fields, input);
        string unpack = string.Join(", ", fields.Select((_, i) => $"(bits & {1 << i}) != 0"));
        string pack = string.Join(" | ", fields.Select((f, i) => $"(next.{f} ? {1 << i} : 0)"));
        var bridge = CSharpSyntaxTree.ParseText($$"""
            public static class Bridge
            {
                public static (int, bool) Run(int bits, bool input)
                {
                    var (next, reply) = Workflow.Step(new State({{unpack}}), input);
                    return ({{pack}}, reply);
                }
            }
            """);
        var compilation = CSharpCompilation.Create("ClosedStep", [tree, bridge], [Core],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, deterministic: true));
        using var bytes = new MemoryStream();
        var emission = compilation.Emit(bytes);
        if (!emission.Success)
            throw new InvalidDataException(emission.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error).ToString());

        bytes.Position = 0;
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            var type = context.LoadFromStream(bytes).GetType("Bridge", throwOnError: true)!;
            return new(fields.Length, type.GetMethod("Run")!.CreateDelegate<Func<int, bool, (int, bool)>>());
        }
        finally { context.Unload(); } // Reclaimable once the delegate is unreachable.
    }

    static string Name(SyntaxToken name)
    {
        string text = name.Text;
        if (text.Length == 0 || text.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new InvalidDataException("Use plain ASCII identifiers.");
        return text;
    }

    static void CheckBody(BlockSyntax body, string[] fields, string input)
    {
        var variables = new HashSet<string>(StringComparer.Ordinal) { input };
        foreach (var statement in body.Statements.SkipLast(1))
        {
            if (statement is not LocalDeclarationStatementSyntax
                {
                    Modifiers.Count: 0, AwaitKeyword.RawKind: 0, UsingKeyword.RawKind: 0,
                    AttributeLists.Count: 0, Declaration:
                    {
                        Type: PredefinedTypeSyntax { Keyword.Text: "bool" },
                        Variables: [{ Initializer.Value: var value } local]
                    }
                } || !Allowed(value))
                throw new InvalidDataException("Expected one initialized bool local per statement.");
            variables.Add(Name(local.Identifier));
        }

        if (body.Statements.LastOrDefault() is not ReturnStatementSyntax
            {
                AttributeLists.Count: 0, Expression: TupleExpressionSyntax { Arguments: [var next, var reply] }
            } || !Plain(next) || !Plain(reply) || !Allowed(reply.Expression)
              || next.Expression is not ObjectCreationExpressionSyntax
                 { Type: IdentifierNameSyntax { Identifier.Text: "State" }, Initializer: null, ArgumentList: { } args }
              || args.Arguments.Count != fields.Length || args.Arguments.Any(a => !Plain(a) || !Allowed(a.Expression)))
            throw new InvalidDataException("Return (new State(...), reply) using positional Boolean expressions.");

        static bool Plain(ArgumentSyntax a) => a.NameColon is null && a.RefKindKeyword.RawKind == 0;

        bool Allowed(ExpressionSyntax e) => e switch
        {
            LiteralExpressionSyntax l => l.IsKind(SyntaxKind.TrueLiteralExpression) || l.IsKind(SyntaxKind.FalseLiteralExpression),
            IdentifierNameSyntax id => variables.Contains(id.Identifier.Text),
            MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.Text: "state" }, Name: IdentifierNameSyntax field
            } access => access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && fields.Contains(field.Identifier.Text),
            ParenthesizedExpressionSyntax p => Allowed(p.Expression),
            PrefixUnaryExpressionSyntax p => p.IsKind(SyntaxKind.LogicalNotExpression) && Allowed(p.Operand),
            BinaryExpressionSyntax b => b.Kind() is (SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression
                or SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression or SyntaxKind.ExclusiveOrExpression)
                && Allowed(b.Left) && Allowed(b.Right),
            ConditionalExpressionSyntax c => Allowed(c.Condition) && Allowed(c.WhenTrue) && Allowed(c.WhenFalse),
            _ => false
        };
    }
}
