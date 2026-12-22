using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

if (args is ["--bindings", var directory])
{
    Bindings.Run(directory);
    return;
}

// Read public metadata without loading application code or a Windows UI runtime.
// Use MSBuild's reference paths so Roslyn can resolve nullable and cross-package signatures.
var format = new SymbolDisplayFormat(
    typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
    genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters |
                     SymbolDisplayGenericsOptions.IncludeTypeConstraints |
                     SymbolDisplayGenericsOptions.IncludeVariance,
    memberOptions: SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeParameters |
                   SymbolDisplayMemberOptions.IncludeModifiers | SymbolDisplayMemberOptions.IncludeConstantValue,
    kindOptions: SymbolDisplayKindOptions.IncludeTypeKeyword,
    parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName |
                      SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue |
                      SymbolDisplayParameterOptions.IncludeExtensionThis,
    propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
    delegateStyle: SymbolDisplayDelegateStyle.NameAndSignature,
    miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
                          SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier |
                          SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);
var shortName = new SymbolDisplayFormat(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
    genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

static string Id(ISymbol symbol) => symbol.GetDocumentationCommentId()
    ?? throw new InvalidDataException($"Missing XML ID for {symbol}.");

// Keep positional record properties and declared overrides. Accessors appear in the
// property/event signature. Delegates already display their Invoke signature.
static string? Exclusion(ISymbol symbol)
{
    if (symbol is IMethodSymbol { AssociatedSymbol: not null }) return "accessor";
    if (symbol.ContainingType.TypeKind == TypeKind.Delegate) return "delegate";
    if (symbol.IsImplicitlyDeclared) return "implicit";
    // A compiler-generated marker on its own is not a reason to omit a public contract.
    // Metadata may present a record struct as a plain struct.
    if (symbol is IMethodSymbol method && (method.ContainingType.IsRecord || method.ContainingType.IsValueType)
        && method.Name is "Equals" or "GetHashCode" or "ToString" or "<Clone>$" or "Deconstruct"
            or "op_Equality" or "op_Inequality"
        && method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() ==
            "System.Runtime.CompilerServices.CompilerGeneratedAttribute")) return "record";
    return null;
}

// Keep the target of each type name. Linking the rendered text by name alone
// confuses generic overloads and identically named desktop controls.
var packages = args.Skip(1).ToHashSet(StringComparer.Ordinal);
IEnumerable<object> Links(ISymbol symbol)
{
    int offset = 0;
    foreach (var part in symbol.ToDisplayParts(format))
    {
        string text = part.ToString();
        if (part.Symbol is INamedTypeSymbol type && packages.Contains(type.ContainingAssembly.Name))
            yield return new { offset, text, id = Id(type.OriginalDefinition) };
        offset += text.Length;
    }
}

static IEnumerable<string> Warnings(ISymbol symbol)
{
    foreach (var attribute in symbol.GetAttributes())
    {
        switch (attribute.AttributeClass?.ToDisplayString())
        {
            case "System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute":
                yield return "RequiresUnreferencedCode";
                break;
            case "System.Diagnostics.CodeAnalysis.RequiresDynamicCodeAttribute":
                yield return "RequiresDynamicCode";
                break;
            case "System.ComponentModel.EditorBrowsableAttribute" when attribute.ConstructorArguments[0].Value is 1:
                yield return "EditorBrowsable";
                break;
        }
    }
}

var entries = new List<object>();
void Walk(INamespaceOrTypeSymbol root)
{
    foreach (var symbol in root.GetMembers())
    {
        if (symbol is INamespaceSymbol ns) Walk(ns);
        if (symbol is not INamedTypeSymbol { DeclaredAccessibility: Accessibility.Public } type) continue;
        var declared = type.GetMembers()
            .Where(m => m is not INamedTypeSymbol && m.DeclaredAccessibility == Accessibility.Public)
            .Select(m => (Member: m, Reason: Exclusion(m))).ToList();
        var bases = type.Interfaces.AsEnumerable<ITypeSymbol>();
        if (type is { TypeKind: TypeKind.Class, BaseType.SpecialType: SpecialType.None })
            bases = bases.Prepend(type.BaseType);
        entries.Add(new
        {
            id = Id(type),
            name = type.ToDisplayString(shortName),
            ns = type.ContainingNamespace.ToDisplayString(),
            signature = (type.IsStatic ? "static " : "") + type.ToDisplayString(format),
            warnings = Warnings(type),
            bases = bases.Select(b => b.ToDisplayString(shortName)),
            excluded = declared.Where(d => d.Reason != null).Select(d => new { id = Id(d.Member), reason = d.Reason }),
            members = declared.Where(d => d.Reason == null).Select(d => d.Member)
                .Select(m => new
                {
                    id = Id(m),
                    name = m is IMethodSymbol { MethodKind: MethodKind.Constructor } ? type.Name : m.Name,
                    signature = m.ToDisplayString(format),
                    links = Links(m),
                    warnings = Warnings(m)
                })
        });
        Walk(type);
    }
}

using var build = JsonDocument.Parse(File.ReadAllBytes(args[0]));
var references = build.RootElement.GetProperty("Items").GetProperty("ReferencePath").EnumerateArray()
    .Select(item => MetadataReference.CreateFromFile(item.GetProperty("FullPath").GetString()!)).ToList();
var compilation = CSharpCompilation.Create("Reference", references: references);
foreach (var name in packages)
{
    var target = references.Single(r => Path.GetFileNameWithoutExtension(r.FilePath) == name);
    var assembly = (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(target)!;
    entries.Clear();
    Walk(assembly.GlobalNamespace);
    if (entries.Count == 0) throw new InvalidDataException($"No exported types in {name}.");
    var output = Path.Combine(Path.GetDirectoryName(args[0])!, name + ".json");
    File.WriteAllText(output, JsonSerializer.Serialize(new { xml = Path.ChangeExtension(target.FilePath, ".xml"), entries }));
}
