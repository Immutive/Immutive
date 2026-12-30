using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Immutive.Invariants.Generator;

[Generator(LanguageNames.CSharp)]
public sealed class Factory : IIncrementalGenerator
{
    internal const string Marker = "Immutive.Invariants.GenerateInvariantFactoryAttribute";
    internal const string Invariant = "Immutive.Invariants.InvariantAttribute";
    private static readonly DiagnosticDescriptor Shape = new("INV001", "Unsafe construction", "{0}",
        "Invariants", DiagnosticSeverity.Error, true);
    internal static readonly DiagnosticDescriptor Rule = new("INV002", "Unsupported rule", "{0}",
        "Invariants", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterSourceOutput(context.SyntaxProvider.ForAttributeWithMetadataName(Marker,
            static (node, _) => node is TypeDeclarationSyntax,
            static (ctx, _) => (Type: (INamedTypeSymbol)ctx.TargetSymbol, ctx.SemanticModel.Compilation)),
            static (output, pair) =>
            {
                try { Generate(output, pair.Type, pair.Compilation); }
                catch (ArgumentException error)
                {
                    output.ReportDiagnostic(Diagnostic.Create(Rule, pair.Type.Locations.FirstOrDefault(), error.Message));
                }
            });
    }

    // GetTypeByMetadataName returns null even for an inaccessible duplicate in another
    // reference. Select the runtime's symbol, including when reached via an extern alias.
    internal static INamedTypeSymbol? RuntimeMarker(Compilation compilation) =>
        compilation.GetTypesByMetadataName(Marker).FirstOrDefault(t => t.ContainingAssembly.Name == "Immutive.Invariants");

    internal static bool IsMarked(INamedTypeSymbol type, INamedTypeSymbol marker) =>
        type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker));

    private static void Generate(SourceProductionContext output, INamedTypeSymbol type, Compilation compilation)
    {
        void Reject(ISymbol target, string reason, DiagnosticDescriptor diagnostic) =>
            output.ReportDiagnostic(Diagnostic.Create(diagnostic, target.Locations.FirstOrDefault(), reason));

        // ForAttributeWithMetadataName also finds unrelated attributes with the same name.
        if (RuntimeMarker(compilation) is not { } marker || !IsMarked(type, marker)) return;
        var members = type.GetMembers();
        var properties = members.OfType<IPropertySymbol>()
            .Where(p => !p.IsStatic && !p.IsImplicitlyDeclared)
            .OrderBy(p => p.Locations[0].SourceSpan.Start).ToArray();
        if (type.TypeKind != TypeKind.Class || !type.IsSealed || type.IsStatic || type.IsFileLocal ||
            type.IsGenericType || type.ContainingType != null || type.BaseType?.SpecialType != SpecialType.System_Object ||
            type.DeclaringSyntaxReferences.Length != 1 ||
            type.DeclaringSyntaxReferences[0].GetSyntax(output.CancellationToken) is not TypeDeclarationSyntax declaration ||
            !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) || declaration.ParameterList != null ||
            type.InstanceConstructors.Any(c => !c.IsImplicitlyDeclared) || properties.Length == 0 ||
            type.Name is "Create" or "TryCreate" ||
            members.Any(m => m.Name is "Create" or "TryCreate" || HasExtraState(m)))
        {
            Reject(type, "Use one sealed partial class or non-positional record without handwritten constructors, " +
                "extra state, explicit layout, Create or TryCreate.", Shape);
            return;
        }

        foreach (var property in properties)
        {
            // Reflection observes getter flow attributes as well as the declared nullable type.
            if (property.Type.IsReferenceType && property.GetMethod is { } getter &&
                property.GetAttributes().Concat(getter.GetReturnTypeAttributes()).Any(a =>
                    a.AttributeClass?.ToDisplayString() == (IsRequiredReference(property)
                        ? "System.Diagnostics.CodeAnalysis.MaybeNullAttribute"
                        : "System.Diagnostics.CodeAnalysis.NotNullAttribute")))
            {
                Reject(property, "Use the declared reference type without conflicting nullability attributes.", Shape);
                return;
            }
            if (!IsSupported(property, marker))
            {
                Reject(property, "Use public get-only auto-properties of supported scalar types or other factory models in this compilation, without partial, custom getters or initializers.", Shape);
                return;
            }
        }

        if (type.AllInterfaces.Any(i => i.ToDisplayString() == "System.ComponentModel.DataAnnotations.IValidatableObject") ||
            members.Prepend(type).Any(m => m is not IPropertySymbol { IsStatic: false } && m.GetAttributes().Any(IsValidation)))
        {
            Reject(type, "Only property-level Range(int, int) is supported from DataAnnotations.", Rule);
            return;
        }

        var options = type.GetAttributes().First(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker))
            .NamedArguments;
        bool generateRules = options.Any(p => p.Key == "GenerateRules" && p.Value.Value is true);
        bool generatePartial = options.Any(p => p.Key == "GeneratePartial" && p.Value.Value is true);
        if (generatePartial && (type.Name == "Partial" || members.Any(m => m.Name == "Partial") ||
            properties.Any(p => p.Name == "Evaluate")))
        {
            Reject(type, "GeneratePartial requires the name Partial and no property named Evaluate.", Shape);
            return;
        }
        if (generateRules && (type.Name is "Rules" or "Input" ||
            members.Any(m => m.Name is "Rules" or "Input" or "get_Rules") || properties.Any(p => p.Name == "Evaluate")))
        {
            Reject(type, "GenerateRules requires the names Rules and Input, and no property named Evaluate.", Shape);
            return;
        }

        var resources = new FactoryResources(type, compilation);
        var source = new FactorySource(type, properties, resources, generateRules, generatePartial);
        var ranges = new Dictionary<string, (int Min, int Max)>();
        bool hasExplicitRule = false;
        foreach (var property in properties)
        {
            if (IsRequiredReference(property))
                source.AddCheck($"@{property.Name} is null", "RequiredAttribute",
                    resources.Constraint(property, "RequiredAttribute()"), property.Name);

            foreach (var attribute in property.GetAttributes().Where(IsValidation))
            {
                if (UnderlyingType(property.Type).SpecialType != SpecialType.System_Int32 ||
                    attribute.AttributeClass?.ToDisplayString() != "System.ComponentModel.DataAnnotations.RangeAttribute" ||
                    attribute.NamedArguments.Length != 0 || attribute.ConstructorArguments.Length != 2 ||
                    attribute.ConstructorArguments[0].Value is not int min ||
                    attribute.ConstructorArguments[1].Value is not int max || min > max)
                {
                    Reject(property, "Only inclusive Range(int, int) on int or int? properties is supported.", Rule);
                    return;
                }
                ranges[property.Name] = (min, max);
                source.AddCheck(FormattableString.Invariant($"@{property.Name} < {min} || @{property.Name} > {max}"),
                    "RangeAttribute", resources.Constraint(property,
                        FormattableString.Invariant($"RangeAttribute({min}, {max})")), property.Name, (min, max));
                hasExplicitRule = true;
            }
        }

        var comparisons = new ComparisonSet();
        var invariant = marker.ContainingAssembly.GetTypeByMetadataName(Invariant);
        foreach (var method in members.OfType<IMethodSymbol>().OrderBy(m => m.Locations.FirstOrDefault()?.SourceSpan.Start))
        {
            var rule = method.GetAttributes().FirstOrDefault(a => a.AttributeClass != null && SymbolEqualityComparer.Default.Equals(a.AttributeClass, invariant));
            if (rule == null)
                continue;

            var inputs = rule.ConstructorArguments.Length == 1 &&
                rule.ConstructorArguments[0] is { Kind: TypedConstantKind.Array, IsNull: false } names
                ? names.Values.Select(n => properties.FirstOrDefault(p => p.Name == n.Value as string)).ToArray()
                : Array.Empty<IPropertySymbol?>();
            var code = rule.NamedArguments.FirstOrDefault(a => a.Key == "Code").Value.Value as string ?? method.Name;
            if (string.IsNullOrWhiteSpace(code) || inputs.Length == 0 || inputs.Length != method.Parameters.Length ||
                inputs.Distinct(SymbolEqualityComparer.Default).Count() != inputs.Length ||
                !method.IsStatic || method.IsGenericMethod || method.MethodKind != MethodKind.Ordinary ||
                type.GetMembers(method.Name).Length != 1 ||
                method.IsPartialDefinition || method.ReturnsByRef || method.ReturnsByRefReadonly ||
                method.ReturnType.SpecialType != SpecialType.System_Boolean ||
                !method.Parameters.Select((p, i) => Matches(p, inputs[i])).All(match => match))
            {
                Reject(method, "Use a uniquely named static bool rule with one matching parameter per " +
                    "distinct named property and a nonblank code.", Rule);
                return;
            }

            var arguments = inputs.Select(p => p!.Name).ToArray();
            ImpossibleComparison.Check(output, compilation, method, arguments, ranges, comparisons);
            // A null input already has its own violation. Do not pass it to a non-nullable rule.
            string guard = string.Join(" && ", inputs.Where(p => IsRequiredReference(p!)).Select(p => $"@{p!.Name} is not null"));
            string call = $"{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.@{method.Name}({string.Join(", ", arguments.Select(n => "@" + n))})";
            source.AddPredicate(guard, call, code, arguments);
            hasExplicitRule = true;
        }

        if (!hasExplicitRule)
        {
            Reject(type, "Declare at least one invariant or Range.", Rule);
            return;
        }
        comparisons.ReportConflict(output);
        // Hint names cannot contain '@' and are compared case-insensitively by Roslyn.
        var identity = SourceText.From(type.ToDisplayString(), Encoding.UTF8).GetChecksum();
        var suffix = BitConverter.ToString(identity.ToArray(), 0, 8).Replace("-", "");
        output.AddSource($"{type.Name}.{suffix}.Factory.g.cs", source.Build());
    }

    private static bool HasExtraState(ISymbol member)
    {
        if (member.IsStatic)
            return false;
        // Overlapping backing fields can overwrite a validated property in the constructor.
        return member is IEventSymbol || member is IFieldSymbol field &&
            (!field.IsImplicitlyDeclared || field.GetAttributes().Any(a =>
                a.AttributeClass?.ToDisplayString() == "System.Runtime.InteropServices.FieldOffsetAttribute"));
    }

    private static bool IsSupported(IPropertySymbol p, INamedTypeSymbol marker) =>
        // A partial definition can look like an auto-property but return a different value.
        // partial の宣言側が get; でも、実装側で検証後の値を変えられる。
        !p.IsPartialDefinition && !p.IsExtern && !p.IsIndexer && !p.ReturnsByRef && !p.ReturnsByRefReadonly &&
        p.GetMethod?.DeclaredAccessibility == Accessibility.Public && p.SetMethod == null &&
        (IsScalar(UnderlyingType(p.Type)) || IsFactoryChild(p, marker)) &&
        p.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is PropertyDeclarationSyntax
            { Initializer: null, AccessorList: { } list } && list.Accessors.Count == 1 &&
        list.Accessors[0] is { Body: null, ExpressionBody: null };

    // An attribute on a referenced assembly is not evidence that its generator ran.
    // A child declared here must pass the same generator and guard before the build succeeds.
    private static bool IsFactoryChild(IPropertySymbol property, INamedTypeSymbol marker) =>
        property.Type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true } child &&
        !SymbolEqualityComparer.Default.Equals(child, property.ContainingType) &&
        SymbolEqualityComparer.Default.Equals(child.ContainingModule, property.ContainingModule) &&
        IsMarked(child, marker);

    private static ITypeSymbol UnderlyingType(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0] : type;

    private static bool IsScalar(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum ||
        type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or
            SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
            SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal or SpecialType.System_DateTime ||
        // Resolve against the assembly defining System.ValueType. A user-defined System.Guid can hold mutable state.
        // 同名の独自構造体を受け入れないよう、System.ValueType の定義元と照合する。
        type is { TypeKind: TypeKind.Struct, Name: "Guid" or "DateOnly" or "TimeOnly" or "DateTimeOffset" or "TimeSpan" } &&
        SymbolEqualityComparer.Default.Equals(type, type.BaseType?.ContainingAssembly.GetTypeByMetadataName("System." + type.Name));

    internal static bool IsRequiredReference(IPropertySymbol p) =>
        p.Type.IsReferenceType && p.NullableAnnotation != NullableAnnotation.Annotated;

    private static bool Matches(IParameterSymbol parameter, IPropertySymbol? property) =>
        property != null && parameter.RefKind == RefKind.None &&
        SymbolEqualityComparer.Default.Equals(parameter.Type, property.Type) &&
        (parameter.NullableAnnotation == NullableAnnotation.Annotated) == (property.NullableAnnotation == NullableAnnotation.Annotated);

    private static bool IsValidation(AttributeData attribute)
    {
        for (var type = attribute.AttributeClass; type != null; type = type.BaseType)
            if (type.ToDisplayString() == "System.ComponentModel.DataAnnotations.ValidationAttribute")
                return true;
        return false;
    }
}
