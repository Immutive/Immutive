using System;
using System.Linq;
using Immutive.StructuralView.Engine;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.Invariants.Generator;

internal sealed class FactoryResources(INamedTypeSymbol model, Compilation compilation)
{
    private readonly AttributeData? defaults = DisplayResources.Default(model);
    private static string Literal(string text) => SymbolDisplay.FormatLiteral(text, true);
    private static string TypeName(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    private static object? Named(AttributeData? attribute, string name) =>
        attribute?.NamedArguments.FirstOrDefault(p => p.Key == name).Value.Value;

    internal bool HasResources => defaults != null;

    internal string Arguments()
    {
        var result = ", typeof(" + TypeName(model) + ")";
        if (defaults == null) return result;
        var factory = model.GetAttributes().First(a => a.AttributeClass?.ToDisplayString() == Factory.Marker);
        var resource = DisplayResources.ResourceType(defaults);
        if (resource == null || resource.SpecialType == SpecialType.System_Void || resource.IsGenericType ||
            resource.IsFileLocal || !compilation.IsSymbolAccessibleWithin(resource, model))
            throw new ArgumentException("Use a non-generic resource type accessible to the generated factory.");
        if (factory.NamedArguments.Any(p => p.Key == "ResourceType") &&
            !SymbolEqualityComparer.Default.Equals(resource, DisplayResources.ResourceType(factory)))
            throw new ArgumentException("Specify the same resource type for the factory and the display resource.");
        return result + ", typeof(" + TypeName(resource) + ")";
    }

    internal string Constraint(IPropertySymbol property, string constructor)
    {
        if (defaults == null) return "";
        var result = ", new global::System.ComponentModel.DataAnnotations." + constructor;
        var label = Label(property);
        return label == null ? result : result + ", static culture => " + label;
    }

    // The default label needs no generated accessor. Emit a provider only for overrides.
    private string? Label(IPropertySymbol property)
    {
        AttributeData? Find(string name) => property.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass?.ToDisplayString() == "Immutive.StructuralView." + name + "Attribute");
        if (Find("StructureDisplayName") is { } display)
        {
            var args = display.ConstructorArguments;
            if (args.Length == 1 && args[0].Value is string text) return Literal(text);
            if (args.Length == 2 && args[0].Value is INamedTypeSymbol provider && args[1].Value is string method &&
                SyntaxFacts.IsValidIdentifier(method))
                return TypeName(provider) + ".@" + method + "(culture)";
            throw new ArgumentException("Invalid display name provider.");
        }
        var annotation = property.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass?.ToDisplayString() == "System.ComponentModel.DataAnnotations.DisplayAttribute");
        if (Named(annotation, "Name") is string name)
        {
            if (Named(annotation, "ResourceType") is not INamedTypeSymbol owner) return Literal(name);
            if (!SyntaxFacts.IsValidIdentifier(name) || !DisplayResources.IsStringProperty(owner, name))
                throw new ArgumentException("Invalid display resource property.");
            return "{ " + DisplayResources.ReadHelper + " return " + DisplayResources.ReadProperty(owner, name) + "; }";
        }
        var individual = Find("StructureDisplayResourceKey");
        if (individual == null && !defaults!.NamedArguments.Any(p => p.Key == "KeyPattern")) return null;
        var resource = Named(individual, "ResourceType") as INamedTypeSymbol ?? DisplayResources.ResourceType(defaults)!;
        var id = Find("StructureSchemaMemberId")?.ConstructorArguments.FirstOrDefault().Value as string ?? property.Name;
        var ns = model.ContainingNamespace;
        var key = individual?.ConstructorArguments.FirstOrDefault().Value as string ??
            DisplayResourcePattern.Key(Named(defaults, "KeyPattern") as string, model.Name, property.Name, id,
                ns.IsGlobalNamespace ? "" : ns.ToDisplayString().Replace("@", ""));
        return "global::Immutive.StructuralView.StructureResourceKey.GetString(typeof(" + TypeName(resource) + "), " +
            Literal(key) + ", culture)";
    }
}
