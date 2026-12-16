using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Immutive.StructuralView.Generator;

/// <summary>公開プロパティの属性が非公開フィールドに付いている場合に通知します。</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StructureAttributeTargetAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor FieldTarget = new(
        "SVGEN004", "構造の属性が非公開フィールドに指定されています",
        "属性 '{0}' は公開プロパティ '{1}' に適用されません。この属性の対象を property: に変更してください。",
        "StructuralView", DiagnosticSeverity.Info, true);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(FieldTarget);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(CheckField, SyntaxKind.AttributeTargetSpecifier);
    }

    private static void CheckField(SyntaxNodeAnalysisContext context)
    {
        var target = (AttributeTargetSpecifierSyntax)context.Node;
        if (target.Identifier.ValueText != "field" || target.Parent is not AttributeListSyntax attributes) return;
        var model = context.SemanticModel;
        var token = context.CancellationToken;
        var property = attributes.Parent switch
        {
            PropertyDeclarationSyntax declaration => model.GetDeclaredSymbol(declaration, token),
            ParameterSyntax parameter when parameter.Parent?.Parent is RecordDeclarationSyntax record =>
                model.GetDeclaredSymbol(record, token)?.GetMembers(parameter.Identifier.ValueText)
                    .OfType<IPropertySymbol>().FirstOrDefault(),
            _ => null
        };
        if (property is not { IsStatic: false, GetMethod.DeclaredAccessibility: Accessibility.Public }) return;
        foreach (var attribute in attributes.Attributes)
        {
            if (model.GetSymbolInfo(attribute, token).Symbol is not IMethodSymbol constructor ||
                constructor.ContainingAssembly.Name != "Immutive.StructuralView" ||
                constructor.ContainingNamespace.ToDisplayString() != "Immutive.StructuralView") continue;
            context.ReportDiagnostic(Diagnostic.Create(FieldTarget, attribute.GetLocation(),
                attribute.Name.ToString(), property.Name));
        }
    }
}
