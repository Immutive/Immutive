using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Immutive.StructuralView.Generator;

[Generator(LanguageNames.CSharp)]
public sealed class StructureValidationGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Invalid = new("SVGEN005", "Invalid validation rule",
        "{0}", "StructuralView", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterSourceOutput(context.SyntaxProvider.ForAttributeWithMetadataName(
            "Immutive.StructuralView.GenerateStructureValidationAttribute",
            static (node, _) => node is TypeDeclarationSyntax, static (ctx, _) => ctx), Emit);
        var roots = context.SyntaxProvider.ForAttributeWithMetadataName(
            "Immutive.StructuralView.GenerateStructureSchemaAttribute",
            static (node, _) => node is TypeDeclarationSyntax, static (ctx, _) => (INamedTypeSymbol)ctx.TargetSymbol);
        // A schema and an invariant factory can coexist without the Validation package.
        var canValidate = context.CompilationProvider.Select(static (compilation, _) =>
            compilation.GetTypeByMetadataName("Immutive.StructuralView.GenerateStructureValidationAttribute") != null);
        context.RegisterSourceOutput(roots.Collect().Combine(canValidate), static (output, input) =>
        {
            var (models, enabled) = input;
            if (!enabled) return;
            var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            foreach (var root in models) Visit(root);

            void Visit(ITypeSymbol symbol)
            {
                if (symbol is IArrayTypeSymbol array) { Visit(array.ElementType); return; }
                if (symbol is not INamedTypeSymbol t || !visited.Add(t)) return;
                foreach (var arg in t.TypeArguments) Visit(arg);
                if (t.DeclaringSyntaxReferences.Length == 0 || t.IsGenericType || t.TypeKind == TypeKind.Enum) return;
                if (t.TypeKind == TypeKind.Class && t.ContainingType == null && !t.IsFileLocal && !t.IsStatic &&
                    !Has(t, "GenerateStructureValidation") && t.GetMembers().Any(m => m.GetAttributes().Any(IsRule)) &&
                    t.DeclaringSyntaxReferences[0].GetSyntax() is TypeDeclarationSyntax declaration &&
                    declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
                    EmitType(output, t, declaration, true);
                foreach (var member in t.GetMembers())
                {
                    if (member.IsStatic || member.DeclaredAccessibility != Accessibility.Public || Has(member, "StructureSchemaIgnore")) continue;
                    if (member is IPropertySymbol { IsIndexer: false } property) Visit(property.Type);
                    else if (member is IFieldSymbol field) Visit(field.Type);
                }
            }
        });

        static bool Has(ISymbol s, string name) => s.GetAttributes().Any(a =>
            a.AttributeClass?.ToDisplayString() == "Immutive.StructuralView." + name + "Attribute");
    }

    private static bool IsRule(AttributeData attribute) => attribute.AttributeClass?.ToDisplayString() is
        "Immutive.StructuralView.StructureRuleAttribute" or "Immutive.Invariants.InvariantAttribute";

    private static void Emit(SourceProductionContext output, GeneratorAttributeSyntaxContext syntax)
        => EmitType(output, (INamedTypeSymbol)syntax.TargetSymbol, (TypeDeclarationSyntax)syntax.TargetNode, false);

    private static void EmitType(SourceProductionContext output, INamedTypeSymbol type, TypeDeclarationSyntax declaration, bool inferred)
    {
        if (type.ContainingType != null || type.IsGenericType || type.IsStatic || type.IsFileLocal ||
            !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            Error(type, "Use a top-level non-generic partial class or record.");
            return;
        }
        var code = new StringBuilder("#nullable enable\n");
        if (!type.ContainingNamespace.IsGlobalNamespace)
            code.Append("namespace ").Append(type.ContainingNamespace.ToDisplayString()).AppendLine(";");
        if (inferred) code.AppendLine("[global::Immutive.StructuralView.GenerateStructureValidation]");
        code.Append(type.IsRecord ? "partial record @" : "partial class @").Append(type.Name).AppendLine(" {");
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        {
            var rules = method.GetAttributes().Where(IsRule).ToArray();
            if (rules.Length == 0) continue;
            if (rules.Length != 1)
            {
                Error(method, "Do not apply both Invariant and StructureRule to the same method.");
                continue;
            }
            var attribute = rules[0];
            if (!method.IsStatic || method.IsGenericMethod || type.GetMembers("__SVValidate_" + method.Name).Length != 0 || method.MethodKind != MethodKind.Ordinary ||
                method.ReturnType.SpecialType != SpecialType.System_Boolean || method.Parameters.Length == 0 ||
                method.Parameters.Any(p => p.RefKind != RefKind.None) || type.GetMembers(method.Name).Length != 1 ||
                attribute.ConstructorArguments.Length != 1 || attribute.ConstructorArguments[0].IsNull ||
                attribute.ConstructorArguments[0].Values.Length != method.Parameters.Length)
            {
                Error(method, "A rule must be an unambiguous static bool method with one value parameter per member.");
                continue;
            }
            var names = attribute.ConstructorArguments[0].Values;
            var args = new string[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var member = type.GetMembers(names[i].Value as string ?? "").FirstOrDefault();
                var value = member switch
                {
                    IPropertySymbol { IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public } p => p.Type,
                    IFieldSymbol f => f.Type,
                    _ => null
                };
                if (member == null || member.IsStatic || member.DeclaredAccessibility != Accessibility.Public ||
                    value == null || value.IsRefLikeType ||
                    !SymbolEqualityComparer.Default.Equals(value, method.Parameters[i].Type) ||
                    member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Immutive.StructuralView.StructureSchemaIgnoreAttribute"))
                {
                    Error(method, $"Parameter {i + 1} requires a matching readable schema member.");
                    break;
                }
                args[i] = "(" + value.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ")args[" + i + "]!";
            }
            if (args.Any(a => a == null)) continue;
            // Qualify the call even when the rule itself is named row or args.
            var call = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ".@" + method.Name;
            // The edit runtime can validate an unchanged immutable row without boxing its inputs.
            // 未変更の行では、候補値の配列を作らず型付きのまま規則を呼ぶ。
            if (type.IsSealed && type.GetMembers("__SVRow_" + method.Name).Length == 0 &&
                names.All(n => SyntaxFacts.IsValidIdentifier((string)n.Value!)))
            {
                code.AppendLine("[global::System.Runtime.CompilerServices.CompilerGenerated]");
                code.Append("private static bool __SVRow_").Append(method.Name)
                    .Append("(@").Append(type.Name).Append(" row) => ").Append(call).Append("(")
                    .Append(string.Join(", ", names.Select(n => "row.@" + n.Value))).AppendLine(");");
            }
            code.AppendLine("[global::System.Runtime.CompilerServices.CompilerGenerated]");
            code.Append("private static bool __SVValidate_").Append(method.Name)
                .Append("(object?[] args) => ").Append(call).Append("(")
                .Append(string.Join(", ", args)).AppendLine(");");
        }
        output.AddSource(type.ToDisplayString() + ".Validation.g.cs", code.AppendLine("}").ToString());
        void Error(ISymbol symbol, string message) =>
            output.ReportDiagnostic(Diagnostic.Create(Invalid, symbol.Locations.FirstOrDefault(), message));
    }
}
