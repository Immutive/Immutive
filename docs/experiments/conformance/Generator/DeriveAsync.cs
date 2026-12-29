using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

// Each sibling scope acquires one lease and uses it for one marked call.
// The port supplies the effect declarations. Helpers are opaque to this spike.
[Generator]
public sealed class DeriveAsyncGenerator : IIncrementalGenerator
{
    static DiagnosticDescriptor Rule(string id, string message) =>
        new(id, "Cannot derive asynchronous workflow", message, "Workflow", DiagnosticSeverity.Error, true);

    static readonly DiagnosticDescriptor Shape = Rule("SYA001",
        "Use sequential using blocks. Mark acquisition and one direct call on each lease with [Suspend]");
    static readonly DiagnosticDescriptor Escape = Rule("SYA002",
        "Only use the lease as the receiver of its operation. Do not copy, capture or pass it elsewhere");
    static readonly DiagnosticDescriptor Twin = Rule("SYA003",
        "Require both disposal interfaces and an accessible Async counterpart with matching parameters and ValueTask<T>");
    static readonly DiagnosticDescriptor Discard = Rule("SYA004",
        "Pass each reply directly to the next guard or to the operation returning the outcome");

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(o => o.AddSource("WorkflowAttributes.g.cs", """
            [global::System.AttributeUsage(global::System.AttributeTargets.Method)]
            internal sealed class DeriveAsyncAttribute : global::System.Attribute { }
            [global::System.AttributeUsage(global::System.AttributeTargets.Method)]
            internal sealed class SuspendAttribute : global::System.Attribute { }
            """));
        var methods = context.SyntaxProvider.ForAttributeWithMetadataName("DeriveAsyncAttribute",
            static (_, _) => true, static (candidate, _) => candidate);
        context.RegisterSourceOutput(methods, static (o, candidate) => Generate(o, candidate));
    }

    static void Generate(SourceProductionContext output, GeneratorAttributeSyntaxContext candidate)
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
            body.DescendantNodes().Any(n => n is AnonymousFunctionExpressionSyntax or QueryExpressionSyntax ||
                n is LocalDeclarationStatementSyntax d && d.UsingKeyword != default ||
                n is StatementSyntax and not (BlockSyntax or LocalDeclarationStatementSyntax or UsingStatementSyntax or
                    IfStatementSyntax or ReturnStatementSyntax or ExpressionStatementSyntax or TryStatementSyntax or ThrowStatementSyntax)))
        {
            Fail(Shape, candidate.TargetNode);
            return;
        }

        var scopes = body.DescendantNodes().OfType<UsingStatementSyntax>().ToArray();
        if (scopes.Length == 0 || scopes[0].Parent is not BlockSyntax sequence)
        {
            Fail(Shape, body);
            return;
        }
        var calls = new HashSet<InvocationExpressionSyntax>();
        var marker = model.Compilation.GetTypeByMetadataName("SuspendAttribute");
        bool Marked(IMethodSymbol target) => target.GetAttributes().Any(a =>
            SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker));
        foreach (var scope in scopes)
        {
            if (scope.Parent != sequence || scope.Statement is not BlockSyntax block ||
                scope.Declaration?.Variables is not [{ Initializer.Value: InvocationExpressionSyntax open } variable] ||
                model.GetDeclaredSymbol(variable) is not ILocalSymbol lease)
            {
                Fail(Shape, scope);
                return;
            }
            InvocationExpressionSyntax? operation = null;
            foreach (var name in block.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (name.Identifier.ValueText != lease.Name ||
                    !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, lease)) continue;
                if (name.Parent is not MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } access ||
                    access.Expression != name || call.Expression != access)
                {
                    Fail(Escape, name);
                    return;
                }
                if (operation != null) { Fail(Shape, call); return; }
                operation = call;
            }
            if (operation == null) { Fail(Shape, block); return; }
            foreach (var call in new[] { open, operation })
            {
                if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol target || !Marked(target))
                {
                    Fail(Shape, call);
                    return;
                }
                if (!HasTwin(model, target, call) ||
                    call == open && !IsLease(model.Compilation, lease.Type, target.ReturnType))
                {
                    Fail(Twin, call);
                    return;
                }
                calls.Add(call);
            }
            if (!PassesReply(model, sequence, scope, block, operation))
            {
                Fail(Discard, operation);
                return;
            }
        }

        foreach (var other in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
            if (!calls.Contains(other) && (model.GetSymbolInfo(other).Symbol is not IMethodSymbol callee || Marked(callee)))
            {
                Fail(Shape, other);
                return;
            }

        // ReplaceNodes visits children first. Keep their rewrites when adding await using.
        var lifted = method.ReplaceNodes(scopes.Cast<SyntaxNode>().Concat(calls), static (_, rewritten) =>
        {
            if (rewritten is UsingStatementSyntax scope) return scope.WithAwaitKeyword(Token(SyntaxKind.AwaitKeyword));
            var call = (InvocationExpressionSyntax)rewritten;
            var member = (MemberAccessExpressionSyntax)call.Expression;
            return AwaitExpression(call.WithExpression(member.WithName(IdentifierName(member.Name.Identifier.ValueText + "Async"))));
        });
        var generated = lifted.WithAttributeLists(default).AddModifiers(Token(SyntaxKind.AsyncKeyword))
            .WithIdentifier(Identifier(sync.Name + "Async"))
            .WithReturnType(ParseTypeName($"global::System.Threading.Tasks.ValueTask<{method.ReturnType}>"));
        var source = CompilationUnit().WithUsings(List(file.Usings.Where(u => u.GlobalKeyword == default)))
            .AddMembers(owner.WithAttributeLists(default).WithMembers(SingletonList<MemberDeclarationSyntax>(generated)));
        output.AddSource($"{sync.ContainingType.Name}.{sync.Name}Async.g.cs",
            "// <auto-generated/>\n#nullable enable\n" + source.NormalizeWhitespace().ToFullString());
    }

    static bool IsLease(Compilation compilation, ITypeSymbol local, ITypeSymbol acquired)
    {
        bool Implements(string name) => local.AllInterfaces.Any(t =>
            SymbolEqualityComparer.Default.Equals(t, compilation.GetTypeByMetadataName(name)));
        return SymbolEqualityComparer.Default.Equals(local, acquired) &&
               Implements("System.IDisposable") && Implements("System.IAsyncDisposable");
    }

    static bool HasTwin(SemanticModel model, IMethodSymbol sync, InvocationExpressionSyntax call)
    {
        var types = SymbolEqualityComparer.IncludeNullability;
        // A derived receiver could hide the Async member we just checked.
        if (call.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver, Name: IdentifierNameSyntax } ||
            !SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(receiver).Type, sync.ContainingType) ||
            call.ArgumentList.Arguments.Any(a => a.Expression is not IdentifierNameSyntax ||
                a.NameColon != null || a.RefKindKeyword != default) ||
            sync is not { IsStatic: false, Arity: 0, ReturnsVoid: false, RefKind: RefKind.None, MethodKind: MethodKind.Ordinary } ||
            sync.ContainingType.GetMembers(sync.Name + "Async") is not [IMethodSymbol
                { IsStatic: false, Arity: 0, RefKind: RefKind.None } twin] ||
            !model.IsAccessible(call.SpanStart, twin) ||
            model.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1") is not { } task ||
            !types.Equals(twin.ReturnType, task.Construct(sync.ReturnType)) ||
            sync.Parameters.Length != twin.Parameters.Length || sync.Parameters.Length != call.ArgumentList.Arguments.Count)
            return false;

        return sync.Parameters.Zip(twin.Parameters).All(p =>
            p.First.RefKind == RefKind.None && p.Second.RefKind == RefKind.None &&
            !p.First.IsParams && !p.Second.IsParams && types.Equals(p.First.Type, p.Second.Type));
    }

    // A local assigned inside a using survives release. A local declared inside
    // must be handed to the final return call before the scope exits.
    static bool PassesReply(SemanticModel model, BlockSyntax sequence, UsingStatementSyntax scope,
                            BlockSyntax block, InvocationExpressionSyntax operation)
    {
        ILocalSymbol? result;
        InvocationExpressionSyntax? consume;
        if (block.Statements is [.., ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax assignment }] &&
            assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) && assignment.Right == operation &&
            assignment.Left is IdentifierNameSyntax id)
        {
            result = model.GetSymbolInfo(id).Symbol as ILocalSymbol;
            int next = sequence.Statements.IndexOf(scope) + 1;
            consume = sequence.Statements.ElementAtOrDefault(next) is IfStatementSyntax
                { Condition: PrefixUnaryExpressionSyntax { Operand: InvocationExpressionSyntax guard } } ? guard : null;
        }
        else if (block.Statements is [.., LocalDeclarationStatementSyntax receive, ReturnStatementSyntax finish] &&
                 receive.Declaration.Variables is [{ Initializer.Value: var value } reply] && value == operation)
        {
            result = model.GetDeclaredSymbol(reply) as ILocalSymbol;
            consume = finish.Expression as InvocationExpressionSyntax;
        }
        else return false;
        return result != null && consume != null && consume.ArgumentList.Arguments.Any(a =>
            a.RefKindKeyword == default && a.Expression is IdentifierNameSyntax name &&
            SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, result));
    }
}
