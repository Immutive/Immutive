using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;

namespace Immutive.Purity;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PurityAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor Effect = new(
        "PURE001", "Hidden state or side effect", "{0} {1}. Pass external values as arguments and keep writes outside the calculation.",
        "Purity", DiagnosticSeverity.Warning, true);
    internal static readonly DiagnosticDescriptor MayThrow = new(
        "PURE002", "Calculation may throw", "{0} may throw ({1})",
        "Purity", DiagnosticSeverity.Info, true);
    internal static readonly DiagnosticDescriptor Unknown = new(
        "PURE003", "Purity could not be verified", "Cannot verify {0} ({1})",
        "Purity", DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor InvalidAssumption = new(
        "PURE004", "Invalid purity assumption", "Cannot assume purity for {0}. {1}.",
        "Purity", DiagnosticSeverity.Warning, true);
    internal static readonly DiagnosticDescriptor Assumed = new(
        "PURE005", "External purity assumed", "{0} relies on an assumption for {1}. The implementation may throw.",
        "Purity", DiagnosticSeverity.Info, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [Effect, MayThrow, Unknown, InvalidAssumption, Assumed];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        // A helper may live in a generated tree even when the entry point is handwritten.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            var marker = start.Compilation.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute");
            if (marker is null) return;
            var assumptions = Assumptions.Read(start.Compilation, start.CancellationToken);
            start.RegisterSyntaxNodeAction(c => Analyze(c, marker, assumptions),
                SyntaxKind.MethodDeclaration, SyntaxKind.Attribute);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol marker, Assumptions assumptions)
    {
        var model = context.SemanticModel;
        var token = context.CancellationToken;
        bool Marked(AttributeSyntax attribute) =>
            model.GetSymbolInfo(attribute, token).Symbol is IMethodSymbol ctor &&
            SymbolEqualityComparer.Default.Equals(ctor.ContainingType, marker);

        if (context.Node is AttributeSyntax attribute)
        {
            if (attribute.Parent?.Parent is MethodDeclarationSyntax) return;
            if (assumptions.ErrorAt(attribute) is { } error)
                context.ReportDiagnostic(error);
            else if (Marked(attribute))
                context.ReportDiagnostic(Diagnostic.Create(Unknown, attribute.GetLocation(),
                    "this declaration", "apply [Pure] to an ordinary static method"));
            return;
        }

        // Use the method as the action's span. In live document analysis Roslyn
        // can filter out diagnostics beyond the narrower attribute span.
        var declaration = (MethodDeclarationSyntax)context.Node;
        foreach (var list in declaration.AttributeLists)
        foreach (var candidate in list.Attributes)
        {
            if (!Marked(candidate) || model.GetDeclaredSymbol(declaration, token) is not IMethodSymbol method)
                continue;
            var inspection = new Inspection(context.Compilation, token, assumptions, context.ReportDiagnostic);
            var diagnostic = inspection.Check(method, declaration.Identifier.GetLocation());
            if (diagnostic != null) context.ReportDiagnostic(diagnostic);
            return;
        }
    }
}
