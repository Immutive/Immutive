using System.Reflection;
using Immutive.StructuralView;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Contracts
{
    private static readonly SymbolDisplayFormat Format = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters |
            SymbolDisplayGenericsOptions.IncludeTypeConstraints | SymbolDisplayGenericsOptions.IncludeVariance,
        memberOptions: SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeModifiers |
            SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters |
            SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeConstantValue |
            SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName |
            SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeExtensionThis |
            SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeOptionalBrackets,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        kindOptions: SymbolDisplayKindOptions.IncludeTypeKeyword,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    internal static void CheckPreviousBinding()
    {
        var runtime = Path.Combine(AppContext.BaseDirectory, "Immutive.StructuralView.dll");
        var previous = Assembly.GetExecutingAssembly().GetReferencedAssemblies().Single(a => a.Name == "StructuralView");
        if (AssemblyName.GetAssemblyName(runtime).Name != "Immutive.StructuralView")
            throw new InvalidOperationException("更新後のアセンブリがありません。");
        try
        {
            Assembly.Load(previous);
            throw new InvalidOperationException("更新前のアセンブリを解決できました。検査環境を確認してください。");
        }
        catch (FileNotFoundException e) when (e.FileName == previous.FullName)
        {
            Console.WriteLine("更新前の参照を解決するには再ビルドが必要です。");
        }
    }

    internal static async Task WriteAsync(string analyzer)
    {
#if CANDIDATE
        const string expected = "Immutive.StructuralView";
#else
        const string expected = "StructuralView";
#endif
        if (typeof(StructureSchema).Assembly.GetName().Name != expected ||
            AssemblyName.GetAssemblyName(analyzer).Name != expected + ".Generator" ||
            typeof(StructureSchema).Assembly.GetExportedTypes().Any(t => t.Namespace != "Immutive.StructuralView"))
            throw new InvalidOperationException("アセンブリ名または公開型の名前空間が一致しません。");
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Check", references: references);
        Inspect(typeof(StructureSchema).Assembly, "api");
        Inspect(typeof(Shop.Order).Assembly, "generated");

        void Inspect(Assembly assembly, string name)
        {
            var symbol = compilation.GetAssemblyOrModuleSymbol(compilation.References.Single(r => r.Display == assembly.Location));
            var types = Types(((IAssemblySymbol)symbol!).GlobalNamespace)
                .Where(t => name == "api" || t.Name.EndsWith("Structure", StringComparison.Ordinal));
            File.WriteAllLines(name + ".txt", types.SelectMany(Signatures).Order(StringComparer.Ordinal));
        }

        // 不正な入力は利用者のビルドから分離する。メッセージや行番号には依存しない。
        var probe = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
            using Immutive.StructuralView;
            [GenerateStructureSchema("generic")] public record Generic<T>(T Value);
            [GenerateStructureSchema("matrix")] public record Matrix(int[,] Items);
            [GenerateStructureSchema("keys")] public record Keys(
                [property: StructureSchemaKey] int A, [property: StructureSchemaKey] int B);
            [GenerateStructureSchema("target")] public record Target([field: StructureSchemaKey] int Id);
            """));
        var classes = Assembly.LoadFrom(analyzer).GetTypes();
        var generators = classes.Where(t => t.IsDefined(typeof(GeneratorAttribute)))
            .Select(t => ((IIncrementalGenerator)Activator.CreateInstance(t)!).AsSourceGenerator());
        var diagnostics = CSharpGeneratorDriver.Create(generators).RunGenerators(probe).GetRunResult().Diagnostics;
        var rules = classes.Where(t => t.IsDefined(typeof(DiagnosticAnalyzerAttribute)))
            .Select(t => (DiagnosticAnalyzer)Activator.CreateInstance(t)!).ToArray();
        if (rules.Length > 0)
            diagnostics = diagnostics.AddRange(await probe.WithAnalyzers([.. rules]).GetAnalyzerDiagnosticsAsync());
        File.WriteAllLines("diagnostics.txt", diagnostics.Select(d =>
        {
            var input = d.Location.SourceTree?.GetRoot().FindToken(d.Location.SourceSpan.Start)
                .Parent?.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            return $"{d.Id} {d.Severity} {input?.Identifier.ValueText}";
        }).Order(StringComparer.Ordinal));
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns)
        => ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(Types));

    private static IEnumerable<string> Signatures(INamedTypeSymbol type)
    {
        if (!Visible(type)) yield break;
        var modifiers = type.IsStatic ? "static " : type.TypeKind != TypeKind.Class ? "" :
            type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : "";
        var bases = type.Interfaces.Select(i => i.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat))
            .Order(StringComparer.Ordinal).ToList();
        if (type.TypeKind == TypeKind.Class && type.BaseType is { SpecialType: not SpecialType.System_Object } parent)
            bases.Insert(0, parent.ToDisplayString());
        if (type.EnumUnderlyingType is { } underlying) bases.Add(underlying.ToDisplayString());
        yield return $"{Attributes(type)}{type.DeclaredAccessibility.ToString().ToLowerInvariant()} {modifiers}{type.ToDisplayString(Format)}" +
            (bases.Count == 0 ? "" : " : " + string.Join(", ", bases));
        foreach (var member in type.GetMembers().Where(Visible))
        {
            if (member is INamedTypeSymbol nested)
            {
                foreach (var item in Signatures(nested)) yield return item;
            }
            else if (member is not IMethodSymbol { AssociatedSymbol: not null })
            {
                var parameters = member is IMethodSymbol m
                    ? string.Concat(m.Parameters.Select(p => Attributes(p, p.Name + ": "))) : "";
                yield return Attributes(member) + parameters + member.ToDisplayString(Format);
            }
        }
    }

    private static string Attributes(ISymbol symbol, string target = "") =>
        string.Concat(symbol.GetAttributes().Where(a => a.AttributeClass?.ToDisplayString() is
            "System.AttributeUsageAttribute" or "System.FlagsAttribute" or "System.ObsoleteAttribute" or
            "System.Diagnostics.CodeAnalysis.NotNullWhenAttribute" or
            "System.Diagnostics.CodeAnalysis.RequiresDynamicCodeAttribute" or
            "System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute")
            .Select(a => $"[{target}{a}] ").Order(StringComparer.Ordinal));

    private static bool Visible(ISymbol symbol) => symbol.DeclaredAccessibility is
        Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal;
}
