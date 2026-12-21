using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Immutive.Invariants.Generator;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class Guard : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Direct = new("INV003", "Bypassed invariant",
        "Use Create or TryCreate for {0}", "Invariants", DiagnosticSeverity.Error, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Direct, Factory.Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(start =>
        {
            var marker = start.Compilation.GetTypeByMetadataName(Factory.Marker);
            var invariant = start.Compilation.GetTypeByMetadataName(Factory.Invariant);
            if (marker == null || invariant == null)
                return;

            bool IsMarked(INamedTypeSymbol type) =>
                type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker));

            start.RegisterOperationAction(c =>
            {
                if (c.Operation.Type is not INamedTypeSymbol model || !IsMarked(model))
                    return;
                // INV001 reserves TryCreate. A filename such as *.Designer.cs is not an exemption.
                if (c.ContainingSymbol is IMethodSymbol { Name: "TryCreate", IsStatic: true } method &&
                    SymbolEqualityComparer.Default.Equals(method.ContainingType, model))
                    return;
                c.ReportDiagnostic(Diagnostic.Create(Direct, c.Operation.Syntax.GetLocation(), model.Name));
            }, OperationKind.ObjectCreation, OperationKind.DynamicObjectCreation);

            // Attributes on local functions and unmarked types never reach the factory generator.
            start.RegisterSyntaxNodeAction(c =>
            {
                if (c.SemanticModel.GetSymbolInfo(c.Node, c.CancellationToken).Symbol is not IMethodSymbol constructor ||
                    !SymbolEqualityComparer.Default.Equals(constructor.ContainingType, invariant))
                    return;
                if (c.Node.Parent?.Parent is MethodDeclarationSyntax method &&
                    c.SemanticModel.GetDeclaredSymbol(method, c.CancellationToken) is IMethodSymbol member &&
                    IsMarked(member.ContainingType) && member.PartialDefinitionPart == null)
                    return;

                c.ReportDiagnostic(Diagnostic.Create(Factory.Rule, c.Node.GetLocation(),
                    "Place the rule on a method of a type marked with GenerateInvariantFactory."));
            }, SyntaxKind.Attribute);
        });
    }
}
