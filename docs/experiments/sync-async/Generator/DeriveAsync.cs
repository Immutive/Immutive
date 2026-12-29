using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

// Spike: one explicit send per scoped lease. This checks the local spelling of
// ownership and the port signatures, not the implementations behind those ports.
[Generator]
public sealed class DeriveAsyncGenerator : IIncrementalGenerator
{
    private static DiagnosticDescriptor Rule(string id, string message) =>
        new(id, "Cannot derive asynchronous workflow", message, "Workflow", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor Shape = Rule("SYA001",
        "Use one static method in a global static partial class and one scoped lease with a single direct Send");
    private static readonly DiagnosticDescriptor Escape = Rule("SYA002",
        "Only use this lease as the receiver of Send. Do not copy, capture or pass it elsewhere");
    private static readonly DiagnosticDescriptor Twin = Rule("SYA003",
        "The lease needs both disposal interfaces and a matching SendAsync returning ValueTask<T> for Send returning T");
    private static readonly DiagnosticDescriptor Discard = Rule("SYA004",
        "Pass the reply directly to the operation returning the outcome");

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(output => output.AddSource("DeriveAsyncAttribute.g.cs", """
            [global::System.AttributeUsage(global::System.AttributeTargets.Method)]
            internal sealed class DeriveAsyncAttribute : global::System.Attribute { }
            """));
        var methods = context.SyntaxProvider.ForAttributeWithMetadataName("DeriveAsyncAttribute",
            static (_, _) => true, static (candidate, _) => candidate);
        context.RegisterSourceOutput(methods, static (output, candidate) => Generate(output, candidate));
    }

    private static void Generate(SourceProductionContext output, GeneratorAttributeSyntaxContext candidate)
    {
        var model = candidate.SemanticModel;
        void Fail(DiagnosticDescriptor rule, SyntaxNode node) =>
            output.ReportDiagnostic(Diagnostic.Create(rule, node.GetLocation()));

        if (candidate.TargetNode is not MethodDeclarationSyntax { Body: { } body } method ||
            method.Parent is not ClassDeclarationSyntax { Parent: CompilationUnitSyntax file } owner ||
            !owner.Modifiers.Any(SyntaxKind.PartialKeyword) || owner.Modifiers.Any(SyntaxKind.FileKeyword) ||
            candidate.TargetSymbol is not IMethodSymbol
            {
                IsStatic: true, IsAsync: false, ReturnsVoid: false, Arity: 0, RefKind: RefKind.None,
                ContainingType: { IsStatic: true, Arity: 0 }
            } sync || sync.Parameters.Any(p => p.RefKind != RefKind.None) ||
            sync.ContainingType.GetMembers(sync.Name).Length != 1 || method.ContainsDirectives ||
            body.DescendantNodes().Any(n => n is AnonymousFunctionExpressionSyntax ||
                n is StatementSyntax and not (BlockSyntax or LocalDeclarationStatementSyntax or
                    IfStatementSyntax or ReturnStatementSyntax or ExpressionStatementSyntax or TryStatementSyntax or ThrowStatementSyntax)) ||
            body.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                .Where(d => d.UsingKeyword != default).ToArray() is not [var rent] ||
            rent.Declaration.Variables is not [{ Initializer.Value: InvocationExpressionSyntax } variable] ||
            model.GetDeclaredSymbol(variable) is not ILocalSymbol local)
        {
            Fail(Shape, candidate.TargetNode);
            return;
        }

        InvocationExpressionSyntax? send = null;
        foreach (var id in body.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (id.Identifier.ValueText != local.Name ||
                !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(id).Symbol, local)) continue;
            if (id.Parent is not MemberAccessExpressionSyntax
                { Name.Identifier.ValueText: "Send", Parent: InvocationExpressionSyntax call } access ||
                access.Expression != id || call.Expression != access)
            {
                Fail(Escape, id);
                return;
            }
            if (send != null)
            {
                Fail(Shape, call);
                return;
            }
            send = call;
        }

        // One direct dispatch followed by return. Disposal can itself suspend.
        if (send == null || rent.Parent is not BlockSyntax
            { Statements: [var first, LocalDeclarationStatementSyntax receive, ReturnStatementSyntax finish] } ||
            first != rent || receive.Declaration.Variables is not [{ Initializer.Value: var result } reply] ||
            body.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(other => other != send &&
                other.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Send" or "SendAsync" }) ||
            result != send || send.ArgumentList.Arguments.Any(a =>
                a.Expression is not IdentifierNameSyntax || a.NameColon != null || a.RefKindKeyword != default))
        {
            Fail(Shape, rent);
            return;
        }
        if (!HasTwin(model, local.Type, send))
        {
            Fail(Twin, send);
            return;
        }
        // A direct hand-off is checkable. Whether the receiving code acts on the reply is not.
        if (model.GetDeclaredSymbol(reply) is not ILocalSymbol received ||
            finish.Expression is not InvocationExpressionSyntax complete ||
            !complete.ArgumentList.Arguments.Any(a => a.RefKindKeyword == default &&
                a.Expression is IdentifierNameSyntax name &&
                SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, received)))
        {
            Fail(Discard, finish);
            return;
        }

        var target = (MemberAccessExpressionSyntax)send.Expression;
        var callAsync = send.WithExpression(target.WithName(IdentifierName("SendAsync")));
        var lifted = method.ReplaceNodes(new SyntaxNode[] { rent, send }, (old, _) => old == rent
            ? rent.WithAwaitKeyword(Token(SyntaxKind.AwaitKeyword))
            : AwaitExpression(callAsync));
        var generated = lifted.WithAttributeLists(default)
            .AddModifiers(Token(SyntaxKind.AsyncKeyword))
            .WithIdentifier(Identifier(sync.Name + "Async"))
            .WithReturnType(ParseTypeName($"global::System.Threading.Tasks.ValueTask<{method.ReturnType}>"));
        var source = CompilationUnit().WithUsings(List(file.Usings.Where(u => u.GlobalKeyword == default)))
            .AddMembers(owner.WithAttributeLists(default).WithMembers(SingletonList<MemberDeclarationSyntax>(generated)));
        output.AddSource($"{sync.ContainingType.Name}.{sync.Name}Async.g.cs",
            "// <auto-generated/>\n#nullable enable\n" + source.NormalizeWhitespace().ToFullString());
    }

    private static bool HasTwin(SemanticModel model, ITypeSymbol lease, InvocationExpressionSyntax send)
    {
        var types = SymbolEqualityComparer.Default;
        bool Supports(string name) => lease.AllInterfaces.Any(t =>
            types.Equals(t, model.Compilation.GetTypeByMetadataName(name)));
        if (!Supports("System.IDisposable") || !Supports("System.IAsyncDisposable") ||
            model.GetSymbolInfo(send).Symbol is not IMethodSymbol
                { IsStatic: false, Arity: 0, ReturnsVoid: false, RefKind: RefKind.None } sync ||
            !types.Equals(sync.ContainingType, lease) ||
            lease.GetMembers("SendAsync") is not [IMethodSymbol { IsStatic: false, Arity: 0 } twin] ||
            !model.IsAccessible(send.SpanStart, twin) ||
            model.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1") is not { } task ||
            !types.Equals(twin.ReturnType, task.Construct(sync.ReturnType)) ||
            sync.Parameters.Length != twin.Parameters.Length ||
            sync.Parameters.Length != send.ArgumentList.Arguments.Count) return false;

        return sync.Parameters.Zip(twin.Parameters).All(pair =>
            pair.First.RefKind == RefKind.None && pair.Second.RefKind == RefKind.None &&
            !pair.First.IsParams && !pair.Second.IsParams && types.Equals(pair.First.Type, pair.Second.Type));
    }
}
