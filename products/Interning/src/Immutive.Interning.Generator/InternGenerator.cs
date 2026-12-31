using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace Immutive.Interning.Generator;

[Generator(LanguageNames.CSharp)]
public sealed class InternGenerator : IIncrementalGenerator
{
    internal const string Marker = "Immutive.Interning.InternableAttribute";
    private static readonly DiagnosticDescriptor Unsupported = new(
        "INTERN001", "Unsupported structural contract", "Cannot intern '{0}': {1}",
        "Interning", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var models = context.SyntaxProvider.ForAttributeWithMetadataName(Marker,
            static (node, _) => node is TypeDeclarationSyntax,
            static (input, token) => Inspect((INamedTypeSymbol)input.TargetSymbol, token));
        context.RegisterSourceOutput(models, static (output, result) =>
        {
            if (result.Error is { } error) output.ReportDiagnostic(error);
            else output.AddSource(result.Hint, result.Source);
        });
    }

    private static (string Hint, string Source, Diagnostic? Error) Inspect(
        INamedTypeSymbol root, CancellationToken token)
    {
        var shapes = new Dictionary<INamedTypeSymbol, Field[]>(SymbolEqualityComparer.Default);
        var path = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        int remaining = 4096;
        if (Visit(root) is { } reason)
            return ("", "", Diagnostic.Create(Unsupported, root.Locations.First(), root.Name, reason));

        // Roslyn compares hint names case-insensitively. C# type names can differ by case.
        var name = root.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var hint = System.BitConverter.ToString(Encoding.UTF8.GetBytes(name)) + ".Interning.g.cs";
        return (hint, Emitter.Render(root, shapes[root]), null);

        // Count every path, even when the same child type occurs more than once.
        // No graph that fails a check reaches emission, even under diagnostic suppression.
        string? Visit(INamedTypeSymbol type)
        {
            token.ThrowIfCancellationRequested();
            if (!path.Add(type)) return $"cyclic dependency on '{type}'";
            if (path.Count > 64 || --remaining < 0)
                return "exceeds 64 levels or 4096 expanded node visits";
            if (!shapes.TryGetValue(type, out var fields))
            {
                if (Read(type, token, out fields) is { } problem) return problem;
                shapes.Add(type, fields);
            }
            foreach (var field in fields)
                if (field.Type.SpecialType == SpecialType.None &&
                    Visit((INamedTypeSymbol)field.Type) is { } failure)
                    return failure;
            path.Remove(type);
            return null;
        }
    }

    // A closed grammar gives us both the full state and deep immutability. In particular
    // no user-defined struct, accessor, conversion, base, copy constructor or extra field.
    private static string? Read(INamedTypeSymbol type, CancellationToken token, out Field[] fields)
    {
        fields = [];
        if (type is not { IsRecord: true, TypeKind: TypeKind.Class, IsSealed: true, IsFileLocal: false,
                ContainingType: null, IsGenericType: false, BaseType.SpecialType: SpecialType.System_Object,
                DeclaredAccessibility: Accessibility.Public or Accessibility.Internal } ||
            type.DeclaringSyntaxReferences.Length != 1 ||
            type.DeclaringSyntaxReferences[0].GetSyntax(token) is not RecordDeclarationSyntax
                { ParameterList.Parameters: { Count: > 0 } parameters, Members.Count: 0, BaseList: null } record ||
            !record.Modifiers.Any(SyntaxKind.PartialKeyword) ||
            !type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == Marker))
            return $"use a single top-level [Internable] sealed partial positional record for '{type}' " +
                "without type parameters, a base list or additional members";

        fields = new Field[parameters.Count];
        for (int i = 0; i < fields.Length; i++)
        {
            var p = parameters[i];
            string name = p.Identifier.ValueText;
            var members = type.GetMembers(name);
            if (p.Modifiers.Count != 0 || p.AttributeLists.Count != 0 ||
                members.Length != 1 || members[0] is not IPropertySymbol { IsStatic: false } property ||
                !Supported(property.Type))
                return $"'{type}.{name}' must be an unmodified positional int, long, bool, string, " +
                    "float, double, decimal or [Internable] child from this compilation";
            fields[i] = new Field(name, property.Type);
        }
        return null;
    }

    private static bool Supported(ITypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Boolean or
        SpecialType.System_String or SpecialType.System_Single or SpecialType.System_Double or
        SpecialType.System_Decimal => true,
        SpecialType.None => type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsRecord: true,
            DeclaringSyntaxReferences.Length: 1 },
        _ => false
    };
}

internal readonly struct Field(string name, ITypeSymbol type)
{
    internal string Name { get; } = "@" + name;
    internal ITypeSymbol Type { get; } = type;
}
