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

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Effect, MayThrow, Unknown];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        // A helper may live in a generated tree even when the entry point is handwritten.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            var marker = start.Compilation.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute");
            if (marker is null) return;
            start.RegisterSyntaxNodeAction(c => Analyze(c, marker), SyntaxKind.Attribute);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol marker)
    {
        var attribute = (AttributeSyntax)context.Node;
        var model = context.SemanticModel;
        var token = context.CancellationToken;
        if (model.GetSymbolInfo(attribute, token).Symbol is not IMethodSymbol ctor ||
            !SymbolEqualityComparer.Default.Equals(ctor.ContainingType, marker)) return;

        if (attribute.Parent?.Parent is not MethodDeclarationSyntax declaration ||
            model.GetDeclaredSymbol(declaration, token) is not IMethodSymbol method)
        {
            context.ReportDiagnostic(Diagnostic.Create(Unknown, attribute.GetLocation(),
                "this declaration", "apply [Pure] to an ordinary static method"));
            return;
        }

        var inspection = new Inspection(context.Compilation, token);
        var diagnostic = inspection.Check(method, declaration.Identifier.GetLocation());
        if (diagnostic != null) context.ReportDiagnostic(diagnostic);
    }
}
