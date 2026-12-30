using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class Probe : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor Edge = new("IMO480", "Observed dependency", "{0}|{1}|{2}",
        "Research", DiagnosticSeverity.Info, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Edge];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSymbolAction(Describe, SymbolKind.NamedType, SymbolKind.Method,
                                     SymbolKind.Property, SymbolKind.Field);
        context.RegisterOperationAction(Observe, OperationKind.Invocation, OperationKind.PropertyReference,
                                       OperationKind.FieldReference);
    }

    static string Name(ISymbol target)
    {
        while (target is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction, ContainingSymbol: not null })
            target = target.ContainingSymbol;
        return target.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
    }

    static void Describe(SymbolAnalysisContext context)
    {
        foreach (var attribute in context.Symbol.GetAttributes())
        {
            if (attribute.AttributeClass is not { } type || attribute.ApplicationSyntaxReference is not { } syntax)
                continue;
            string ns = type.ContainingNamespace.ToDisplayString();
            if (!ns.StartsWith("Immutive.", StringComparison.Ordinal) &&
                ns != "System.ComponentModel.DataAnnotations") continue;
            string label = Name(type);
            if (label == "System.ComponentModel.DataAnnotations.RangeAttribute" &&
                attribute.ConstructorArguments is [{ Value: int lo }, { Value: int hi }])
                label += $"({lo},{hi})";
            context.ReportDiagnostic(Diagnostic.Create(Edge, syntax.GetSyntax(context.CancellationToken).GetLocation(),
                "attribute", Name(context.Symbol), label));
        }
    }

    static void Observe(OperationAnalysisContext context)
    {
        var operation = context.Operation;
        var model = context.Compilation.GetSemanticModel(operation.Syntax.SyntaxTree);
        var token = context.CancellationToken;
        // An operation callback can refer to the outer method even inside a local function.
        var enclosing = model.GetEnclosingSymbol(operation.Syntax.SpanStart, token) ?? context.ContainingSymbol;
        void Add(string kind, string to) => context.ReportDiagnostic(Diagnostic.Create(Edge,
            operation.Syntax.GetLocation(), kind, Name(enclosing), to));
        if (operation is IMemberReferenceOperation member)
        {
            if (member.Member.ContainingType?.Locations.Any(l => l.IsInSource) == true &&
                (operation.Parent is not ISimpleAssignmentOperation assignment || assignment.Target != operation))
                Add("read", Name(member.Member));
            return;
        }
        if (operation is not IInvocationOperation call || call.Syntax is not InvocationExpressionSyntax syntax)
            return;
        var method = call.TargetMethod;
        if (method.Locations.Any(l => l.IsInSource)) Add("call", Name(method));
        if (syntax.Expression is not MemberAccessExpressionSyntax access) return;
        var receiver = model.GetTypeInfo(access.Expression, token).Type;
        if (receiver is null) return;
        if (method.ContainingType.ToDisplayString() == "System.Linq.Enumerable" ||
            receiver.ContainingAssembly?.Name == "Immutive.ValueCollections" ||
            receiver.ContainingAssembly?.Name == "System.Collections.Immutable")
            Add("use", Name(receiver) + "." + method.Name);
        if (receiver.ContainingNamespace?.ToDisplayString().StartsWith("Immutive.StructuralView",
                StringComparison.Ordinal) == true)
            Add("edit", Name(method.ContainingType) + "." + method.Name);
        if (model.GetInterceptorMethod(syntax, token) is { } interceptor)
            Add("intercept", Name(receiver) + "." + method.Name + " via " +
                interceptor.ContainingNamespace.ToDisplayString() + "." + interceptor.Name);
    }
}
