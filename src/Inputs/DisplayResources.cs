using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;

namespace Immutive;

// Resolve the opt-in metadata in either generator, without loading the other package.
// どちらの生成器も他方のパッケージを読み込まず、モデル上の同じ指定を解決する。
internal static class DisplayResources
{
    private const string Factory = "Immutive.Invariants.GenerateInvariantFactoryAttribute";
    private const string Display = "Immutive.StructuralView.StructureDisplayResourceAttribute";

    private static AttributeData? Declared(ISymbol owner) =>
        owner.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == Display);

    internal static AttributeData? Default(ISymbol owner) =>
        Declared(owner) ?? Declared(owner.ContainingAssembly) ?? owner.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass?.ToDisplayString() == Factory && a.NamedArguments.Any(p => p.Key == "ResourceType"));

    internal static INamedTypeSymbol? ResourceType(AttributeData? resource) =>
        (resource?.AttributeClass?.ToDisplayString() == Factory
            ? resource.NamedArguments.FirstOrDefault(p => p.Key == "ResourceType").Value.Value
            : resource?.ConstructorArguments.FirstOrDefault().Value) as INamedTypeSymbol;

    internal static bool IsStringProperty(INamedTypeSymbol type, string name) =>
        PublicProperty(type, name, p => p.SpecialType == SpecialType.System_String);

    private static bool PublicProperty(INamedTypeSymbol type, string name, Func<ITypeSymbol, bool> matches)
        => type.GetMembers(name).OfType<IPropertySymbol>().Any(p =>
            p is { IsStatic: true, IsAbstract: false, IsVirtual: false, IsIndexer: false,
                RefKind: RefKind.None, GetMethod.DeclaredAccessibility: Accessibility.Public }
            && matches(p.Type));

    internal static string ReadProperty(INamedTypeSymbol type, string name)
    {
        var owner = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var read = "ReadResource(culture, static () => " + owner + ".@" + name + ")";
        // 標準のリソース生成器が作った型ではカルチャを明示して検索できる。
        // プロパティ名とキーが異なる場合は生成された getter に任せる。
        if (type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.CodeDom.Compiler.GeneratedCodeAttribute" &&
                a.ConstructorArguments.FirstOrDefault().Value as string == "System.Resources.Tools.StronglyTypedResourceBuilder") &&
            PublicProperty(type, "ResourceManager", p => p.ToDisplayString() == "System.Resources.ResourceManager"))
            read = owner + ".ResourceManager.GetString(" + SymbolDisplay.FormatLiteral(name, true) + ", culture) ?? " + read;
        return read;
    }

    internal const string ReadHelper = """
static string? ReadResource(global::System.Globalization.CultureInfo culture, global::System.Func<string?> read)
    {
        var previous = global::System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            global::System.Globalization.CultureInfo.CurrentUICulture = culture;
            return read();
        }
        finally
        {
            global::System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }
""";
}
