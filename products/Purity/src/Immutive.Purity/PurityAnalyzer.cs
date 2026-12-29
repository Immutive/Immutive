using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Collections.Immutable;
using System.Linq;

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
                SyntaxKind.MethodDeclaration, SyntaxKind.Attribute, SyntaxKind.ParenthesizedLambdaExpression,
                SyntaxKind.ConstructorDeclaration, SyntaxKind.PropertyDeclaration, SyntaxKind.IndexerDeclaration,
                SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration, SyntaxKind.RecordStructDeclaration);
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
            bool impure = contracts.IsImpureMarker(ctor.ContainingType);
            if (!impure && !contracts.IsPureMarker(ctor.ContainingType)) return;
            ISymbol? symbol = target switch
            {
                LambdaExpressionSyntax lambdaTarget =>
                    (model.GetOperation(lambdaTarget, token) as IAnonymousFunctionOperation)?.Symbol,
                TypeDeclarationSyntax type when attribute.Parent is AttributeListSyntax { Target.Identifier.ValueText: "method" } =>
                    PrimaryConstructor(type, context),
                ParameterSyntax parameter when attribute.Parent is AttributeListSyntax { Target.Identifier.ValueText: "property" } =>
                    model.GetDeclaredSymbol(parameter, token)?.ContainingType.GetMembers(parameter.Identifier.ValueText)
                        .OfType<IPropertySymbol>().FirstOrDefault(p => DeclaredBy(p, parameter)),
                _ => model.GetDeclaredSymbol(target, token)
            };
            if (impure)
            {
                if (symbol != null && contracts.Declared(symbol) == Selection.Conflict)
                    context.ReportDiagnostic(Diagnostic.Create(Conflict, attribute.GetLocation(),
                        symbol.Name.Length == 0 ? "this lambda" : symbol.Name));
            }
            else if (target is ParameterSyntax parameter && symbol is IPropertySymbol { GetMethod: { } get })
                Inspect(get, parameter.Identifier, storage: true);
            else if (symbol is not (INamedTypeSymbol or IPropertySymbol { GetMethod: not null } or
                     IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.Constructor or
                        MethodKind.PropertyGet or MethodKind.AnonymousFunction or MethodKind.ExplicitInterfaceImplementation }))
                context.ReportDiagnostic(Diagnostic.Create(Unknown, attribute.GetLocation(), contracts.Severity(Unknown),
                    additionalLocations: null, properties: null, messageArgs:
                    ["this declaration", "apply [Pure] to a method, lambda, instance constructor, getter, class or struct"]));
            return;
        }

        // Document analysis filters diagnostics outside the registered node.
        // Use the entire lambda so a diagnostic can point into its body.
        if (context.Node is ParenthesizedLambdaExpressionSyntax lambda)
        {
            if (lambda.AttributeLists.Count == 0 ||
                model.GetOperation(lambda, token) is not IAnonymousFunctionOperation operation ||
                contracts.Declared(operation.Symbol) != Selection.Pure) return;
            var inspection = new Inspection(context.Compilation, token, contracts, assumptions, context.ReportDiagnostic, model);
            if (inspection.CheckLambda(operation, lambda.ArrowToken.GetLocation()) is { } found)
                context.ReportDiagnostic(found);
            return;
        }

        // In opt-in code a plain member on an unmarked, non-partial type has
        // no possible selection. Its body is still inspected if called by
        // checked code. Never guess an attribute's identity from its spelling.
        if (!contracts.PureByDefault && context.Node is MemberDeclarationSyntax { AttributeLists.Count: 0 } member &&
            member is MethodDeclarationSyntax or ConstructorDeclarationSyntax or BasePropertyDeclarationSyntax &&
            member.Parent is TypeDeclarationSyntax { AttributeLists.Count: 0 } typeOwner &&
            !typeOwner.Modifiers.Any(SyntaxKind.PartialKeyword) &&
            !(member is BasePropertyDeclarationSyntax { AccessorList: { } accessors } &&
              accessors.Accessors.Any(a => a.AttributeLists.Count != 0))) return;

        switch (context.Node)
        {
            case MethodDeclarationSyntax method:
                Inspect(model.GetDeclaredSymbol(method, token), method.Identifier);
                break;
            case ConstructorDeclarationSyntax constructor when !constructor.Modifiers.Any(SyntaxKind.StaticKeyword):
                Inspect(model.GetDeclaredSymbol(constructor, token), constructor.Identifier);
                break;
            case BasePropertyDeclarationSyntax property:
                if (model.GetDeclaredSymbol(property, token) is not IPropertySymbol
                    { PartialImplementationPart: null, GetMethod: { } getter }) return;
                // A plain auto-property is storage. Only a marker on the
                // property or getter requests a separate check for that read.
                var storage = property.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)
                    && a.Body == null && a.ExpressionBody == null) == true;
                Inspect(getter, property is PropertyDeclarationSyntax p ? p.Identifier :
                    ((IndexerDeclarationSyntax)property).ThisKeyword, storage);
                break;
            case TypeDeclarationSyntax type when type.ParameterList != null:
                Inspect(PrimaryConstructor(type, context), type.Identifier);
                break;
            case TypeDeclarationSyntax type when HasInitializers(type):
                Inspect(InitializerConstructor(type, context, contracts), type.Identifier);
                break;
        }

        void Inspect(IMethodSymbol? method, SyntaxToken identifier, bool storage = false)
        {
            if (method == null || method.PartialImplementationPart != null ||
                !contracts.Check(method, context.IsGeneratedCode, storage)) return;
            var check = new Inspection(context.Compilation, token, contracts, assumptions, context.ReportDiagnostic, model);
            if (check.Check(method, identifier.GetLocation()) is { } diagnostic)
                context.ReportDiagnostic(diagnostic);
        }
    }

    private static bool DeclaredBy(ISymbol symbol, SyntaxNode declaration) =>
        symbol.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == declaration.SyntaxTree && r.Span == declaration.Span);

    private static IMethodSymbol? PrimaryConstructor(TypeDeclarationSyntax type, SyntaxNodeAnalysisContext context) =>
        context.SemanticModel.GetDeclaredSymbol(type, context.CancellationToken)?
            .InstanceConstructors.FirstOrDefault(c => DeclaredBy(c, type));

    // A handwritten initializer needs one root even when all constructors
    // are implicit or generated. A selected constructor already checks it.
    private static IMethodSymbol? InitializerConstructor(TypeDeclarationSyntax type,
        SyntaxNodeAnalysisContext context, Contracts contracts)
    {
        var token = context.CancellationToken;
        if (context.SemanticModel.GetDeclaredSymbol(type, token) is not INamedTypeSymbol owner) return null;
        IMethodSymbol? ctor = null;
        foreach (var candidate in owner.InstanceConstructors)
        {
            if (candidate.IsImplicitlyDeclared)
            {
                // A zero-initialized struct does not execute field initializers.
                if (owner.IsReferenceType && candidate.Parameters.IsEmpty) ctor = candidate;
                continue;
            }
            if (!contracts.Check(candidate, generated: false) ||
                candidate.DeclaringSyntaxReferences is not { Length: 1 } declarations) continue;
            var declaration = declarations[0];
            if (contracts.Check(candidate, Generated(declaration.SyntaxTree))) return null;
            // Prefer the constructor executing the shared initializer over
            // a generated overload delegating to it via this(...).
            if (declaration.GetSyntax(token) is ConstructorDeclarationSyntax c &&
                c.Initializer?.IsKind(SyntaxKind.ThisConstructorInitializer) == true) continue;
            ctor ??= candidate;
        }
        if (ctor == null) return null;
        foreach (var part in owner.DeclaringSyntaxReferences)
        {
            if (part.SyntaxTree == type.SyntaxTree && part.Span == type.Span) break;
            if (part.GetSyntax(token) is TypeDeclarationSyntax other && HasInitializers(other) &&
                contracts.Check(ctor, Generated(part.SyntaxTree))) return null;
        }
        return ctor;

        bool Generated(SyntaxTree tree)
        {
            var generated = context.Compilation.Options.SyntaxTreeOptionsProvider?.IsGenerated(tree, token);
            if (generated == GeneratedKind.MarkedGenerated) return true;
            if (generated == GeneratedKind.NotGenerated) return false;
            return tree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                tree.FilePath.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) ||
                tree.FilePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase) ||
                tree.FilePath.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase) ||
                tree.GetRoot(token).GetLeadingTrivia().ToString().IndexOf("<auto-generated", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    private static bool HasInitializers(TypeDeclarationSyntax type) => type.Members.Any(member => member switch
    {
        PropertyDeclarationSyntax { Initializer: not null } p => !p.Modifiers.Any(SyntaxKind.StaticKeyword),
        BaseFieldDeclarationSyntax f => !f.Modifiers.Any(SyntaxKind.StaticKeyword) && !f.Modifiers.Any(SyntaxKind.ConstKeyword) &&
            f.Declaration.Variables.Any(v => v.Initializer != null),
        _ => false
    });
}
