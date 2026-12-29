using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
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

    private static readonly DiagnosticDescriptor Conflict = new(
        "PURE006", "Conflicting purity declarations", "Choose either [Pure] or [Impure] on {0}",
        "Purity", DiagnosticSeverity.Error, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [Effect, MayThrow, Unknown, InvalidAssumption, Assumed, Conflict];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        // A helper may live in a generated tree even when the entry point is handwritten.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            var marker = start.Compilation.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute");
            if (marker is null) return;
            var contracts = new Contracts(start.Compilation.Assembly, marker);
            var assumptions = Assumptions.Read(start.Compilation, contracts, start.CancellationToken);
            start.RegisterSyntaxNodeAction(c => Analyze(c, contracts, assumptions),
                SyntaxKind.MethodDeclaration, SyntaxKind.Attribute, SyntaxKind.ParenthesizedLambdaExpression);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, Contracts contracts, Assumptions assumptions)
    {
        var model = context.SemanticModel;
        var token = context.CancellationToken;
        if (context.Node is AttributeSyntax attribute)
        {
            if (assumptions.ErrorAt(attribute) is { } error)
            {
                context.ReportDiagnostic(error);
                return;
            }
            if (model.GetSymbolInfo(attribute, token).Symbol is not IMethodSymbol ctor ||
                attribute.Parent?.Parent is not { } target) return;
            if (contracts.IsImpureMarker(ctor.ContainingType))
            {
                var symbol = target is LambdaExpressionSyntax lambdaTarget
                    ? (model.GetOperation(lambdaTarget, token) as IAnonymousFunctionOperation)?.Symbol
                    : model.GetDeclaredSymbol(target, token);
                if (symbol != null && contracts.Declared(symbol) == Selection.Conflict)
                    context.ReportDiagnostic(Diagnostic.Create(Conflict, attribute.GetLocation(),
                        symbol.Name.Length == 0 ? "this lambda" : symbol.Name));
            }
            else if (contracts.IsPureMarker(ctor.ContainingType) &&
                     target is not (MethodDeclarationSyntax or TypeDeclarationSyntax or LambdaExpressionSyntax))
                context.ReportDiagnostic(Diagnostic.Create(Unknown, attribute.GetLocation(), contracts.Severity(Unknown),
                    additionalLocations: null, properties: null, messageArgs:
                    ["this declaration", "apply [Pure] to a method, lambda, class or struct"]));
            return;
        }

        // Document analysis filters diagnostics outside the registered node.
        // Use the entire lambda so a diagnostic can point into its body.
        if (context.Node is ParenthesizedLambdaExpressionSyntax lambda)
        {
            if (lambda.AttributeLists.Count == 0 ||
                model.GetOperation(lambda, token) is not IAnonymousFunctionOperation operation ||
                contracts.Declared(operation.Symbol) != Selection.Pure) return;
            var inspection = new Inspection(context.Compilation, token, contracts, assumptions, context.ReportDiagnostic);
            if (inspection.CheckLambda(operation, lambda.ArrowToken.GetLocation()) is { } found)
                context.ReportDiagnostic(found);
            return;
        }

        // Inspect each source method once, including other parts of a marked
        // partial type. Neither synthesized record methods nor nested types opt in.
        var declaration = (MethodDeclarationSyntax)context.Node;
        if (model.GetDeclaredSymbol(declaration, token) is not IMethodSymbol method ||
            method.PartialImplementationPart != null ||
            !contracts.Check(method, context.IsGeneratedCode)) return;
        var check = new Inspection(context.Compilation, token, contracts, assumptions, context.ReportDiagnostic);
        if (check.Check(method, declaration.Identifier.GetLocation()) is { } diagnostic)
            context.ReportDiagnostic(diagnostic);
    }
}
