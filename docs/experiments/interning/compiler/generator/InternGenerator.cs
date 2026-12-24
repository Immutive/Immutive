using Immutive.Immutability;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Immutable;
using System.Text;

namespace Research;

[Generator]
public sealed class InternGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, Generate);

    internal sealed record Field(string Property, string Name, string Type, bool Child);
    internal sealed record Factory(string Parameters, string[] Arguments, bool Partial);
    internal sealed record Model(string Namespace, string Name, bool Forced, Field[] Fields, Factory Factory);

    private static void Generate(SourceProductionContext output, Compilation compilation)
    {
        var token = output.CancellationToken;
        var entries = new Dictionary<INamedTypeSymbol, TypeDeclarationSyntax>(SymbolEqualityComparer.Default);
        foreach (var tree in compilation.SyntaxTrees)
        {
            var semantic = compilation.GetSemanticModel(tree);
            foreach (var decl in tree.GetRoot(token).DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                if (decl.AttributeLists.Count == 0 ||
                    semantic.GetDeclaredSymbol(decl, token) is not INamedTypeSymbol type ||
                    !Has(type, "Internable") && !Has(type, "Interned")) continue;
                entries[type] = decl;
            }
        }
        if (entries.Count == 0) return;

        var errors = new List<Diagnostic>();
        void Fail(TypeDeclarationSyntax where, string id, string message) =>
            errors.Add(Diagnostic.Create(new DiagnosticDescriptor(id, "Unsupported interning contract", "{0}",
                "Research", DiagnosticSeverity.Error, true), where.Identifier.GetLocation(), message));

        var models = new List<Model>();
        if (compilation.Assembly.GetTypeByMetadataName("Interning.IKey`1") is null)
            Fail(entries.Values.First(), "POC100", "Include the runtime in this assembly. Its lookup hook is internal.");
        else
        {
            // The grammar below is an additional structural check, never a replacement for deep immutability.
            foreach (var (type, decl) in entries)
            {
                if (type.ContainingType is not null || type.IsGenericType || type.IsFileLocal ||
                    type.DeclaringSyntaxReferences.Length != 1 || !decl.Modifiers.Any(SyntaxKind.PartialKeyword))
                    Fail(decl, "POC101", "Use a single, top-level, non-generic partial type.");
                else
                {
                    var result = Check(type, decl, compilation.GetSemanticModel(decl.SyntaxTree), entries);
                    if (result.Model is { } model) models.Add(model);
                    else Fail(decl, "POC102", result.Reason);
                }
            }
            if (!errors.Any(d => d.Id == "POC101"))
            {
                foreach (var (where, diagnostic) in Inspect(compilation, entries, token))
                    Fail(where, "POC103", diagnostic.Id + " " + diagnostic.GetMessage());
            }
        }

        // No dependent node may be emitted with an unverified child, even if the error is suppressed.
        if (errors.Count != 0)
        {
            foreach (var error in errors) output.ReportDiagnostic(error);
            return;
        }
        foreach (var model in models)
            output.AddSource($"{model.Namespace}.{model.Name}.g.cs", Emitter.Source(model));
    }

    internal static bool Has(ISymbol type, string name) => type.GetAttributes().Any(a =>
        a.AttributeClass?.ToDisplayString() == $"Interning.{name}Attribute");

    // Run the product's unmodified engine against an isolated view. No [Immutable] in caller code,
    // no changes to ordinary IMM00x severity, and no dependency on another generator's run order.
    private static IEnumerable<(TypeDeclarationSyntax, Diagnostic)> Inspect(Compilation original,
        Dictionary<INamedTypeSymbol, TypeDeclarationSyntax> entries, CancellationToken token)
    {
        var options = (CSharpParseOptions)original.SyntaxTrees.First().Options;
        if (original.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute") is null)
            CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: options)
                .RunGeneratorsAndUpdateCompilation(original, out original, out _, token);
        var shadow = new StringBuilder();
        foreach (var type in entries.Keys)
        {
            bool ns = !type.ContainingNamespace.IsGlobalNamespace;
            if (ns) shadow.AppendLine($"namespace {type.ContainingNamespace} {{");
            if (!type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() ==
                "Immutive.Immutability.ImmutableAttribute"))
                shadow.AppendLine("[global::Immutive.Immutability.Immutable]");
            shadow.AppendLine($"partial {(type.IsRecord ? "record" : "class")} @{type.Name} {{ }}");
            if (ns) shadow.AppendLine("}");
        }
        var tree = CSharpSyntaxTree.ParseText(shadow.ToString(), options, "Inspection.cs", cancellationToken: token);
        var inspected = original.AddSyntaxTrees(tree).WithOptions(original.Options
            .WithSpecificDiagnosticOptions(ImmutableDictionary<string, ReportDiagnostic>.Empty)
            .WithSyntaxTreeOptionsProvider(null).WithReportSuppressedDiagnostics(true));
        var checks = new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), null,
            concurrentAnalysis: false, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: true);
        var diagnostics = inspected.WithAnalyzers([new ImmutabilityAnalyzer()], checks)
            .GetAnalyzerDiagnosticsAsync(token).GetAwaiter().GetResult();
        var targets = entries.ToDictionary(e => e.Key.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            e => e.Value);
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Id is not ("IMM001" or "IMM002") || diagnostic.Location.SourceTree is not { } source ||
                source.GetRoot(token).FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<TypeDeclarationSyntax>()
                    is not { } syntax || inspected.GetSemanticModel(source).GetDeclaredSymbol(syntax, token) is not { } symbol)
            {
                // Analyzer failures must never become successful verifications.
                yield return (entries.Values.First(), diagnostic);
                continue;
            }
            // Ordinary [Immutable] siblings retain their product warning even if the simple name matches.
            if (targets.TryGetValue(symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), out var where))
                yield return (where, diagnostic);
        }
    }

    private static (Model? Model, string Reason) Check(INamedTypeSymbol type, TypeDeclarationSyntax declaration,
        SemanticModel semantic, Dictionary<INamedTypeSymbol, TypeDeclarationSyntax> entries)
    {
        bool forced = Has(type, "Interned");
        if (forced == Has(type, "Internable") || !type.IsSealed || type.DeclaredAccessibility != Accessibility.Public ||
            type.BaseType?.SpecialType != SpecialType.System_Object || declaration.BaseList is not null)
            return (null, "Choose exactly one marker on a public sealed type without base list.");
        bool Reserved(string name) => name is "__Key" or "__Lookup" ||
            (forced ? name is "With" or "Create" : name == "CreateInterned");
        if (Reserved(type.Name) || type.GetMembers().Any(m => Reserved(m.Name)))
            return (null, "Generated name already in use.");
        var fields = new List<Field>();
        if (forced)
        {
            if (declaration is not ClassDeclarationSyntax { ParameterList: null })
                return (null, "[Interned] requires a class with a generated private constructor. Record copies bypass it.");
            foreach (var member in declaration.Members)
            {
                if (member is not PropertyDeclarationSyntax
                    {
                        Initializer: null, AttributeLists.Count: 0, Modifiers.Count: 1,
                        AccessorList.Accessors: [{ Body: null, ExpressionBody: null, Keyword.RawKind: (int)SyntaxKind.GetKeyword }]
                    } property || semantic.GetDeclaredSymbol(property) is not IPropertySymbol
                    { DeclaredAccessibility: Accessibility.Public, IsStatic: false } symbol ||
                    !Add(symbol.Name, symbol.Type))
                    return (null, "Use only public get-only auto-properties of supported types.");
            }
            if (fields.Select(f => f.Type).Distinct().Count() != fields.Count)
                return (null, "With overloads require different property types in this probe.");
        }
        else
        {
            if (declaration is not RecordDeclarationSyntax { ParameterList: { } list } ||
                declaration.Members.Any(m => m is not MethodDeclarationSyntax method ||
                    !method.Modifiers.Any(SyntaxKind.StaticKeyword)))
                return (null, "Only positional records without extra state, constructors or instance members.");
            foreach (var p in list.Parameters)
            {
                if (p.AttributeLists.Count != 0 || p.Default != null || p.Modifiers.Count != 0 ||
                    semantic.GetDeclaredSymbol(p) is not IParameterSymbol parameter || !Add(parameter.Name, parameter.Type))
                    return (null, "Unsupported positional state. No inferred equality fallback.");
            }
        }
        if (fields.Count is < 1 or > 8 || fields.Select(f => f.Name).Distinct().Count() != fields.Count)
            return (null, "Use 1–8 distinct fields.");
        // Runtime traversal has no identity memo. Count repeated edges, even into an already visited type.
        int visits = 4096;
        if (UnsafeGraph(type, new(SymbolEqualityComparer.Default)))
            return (null, "Cyclic schema, depth over 64, or over 4096 expanded visits.");

        var factories = type.GetMembers().OfType<IMethodSymbol>().Where(m => Has(m, "InterningFactory")).ToArray();
        if (type.GetMembers("Create").Length != factories.Length)
            return (null, "A single Create requires an explicit [InterningFactory] selection.");
        Factory? factory = factories.Length switch
        {
            0 => new(string.Join(", ", fields.Select(f => $"{f.Type} @{f.Name}")),
                fields.Select(f => "@" + f.Name).ToArray(), false),
            1 => BindFactory(factories[0], type, fields, semantic),
            _ => null
        };
        return factory is null
            ? (null, "Unsupported factory. Use explicit context.Intern(Create(...)) or an audited prepare/build split.")
            : (new(type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString(),
                type.Name, forced, fields.ToArray(), factory), "");

        bool Add(string name, ITypeSymbol state)
        {
            string arg = char.ToLowerInvariant(name[0]) + name[1..];
            if (arg == "context" || arg.StartsWith("__", StringComparison.Ordinal) ||
                state.NullableAnnotation == NullableAnnotation.Annotated) return false;
            bool child = state.SpecialType is not (SpecialType.System_String or SpecialType.System_Int32);
            if (child && (state is not INamedTypeSymbol named || !entries.ContainsKey(named))) return false;
            fields.Add(new(name, arg, state.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), child));
            return true;
        }

        bool UnsafeGraph(INamedTypeSymbol node, HashSet<INamedTypeSymbol> path)
        {
            if (--visits < 0 || path.Count >= 64 || !path.Add(node)) return true;
            foreach (var field in node.GetMembers().OfType<IFieldSymbol>())
                if (!field.IsStatic && field.Type is INamedTypeSymbol child && entries.ContainsKey(child) &&
                    UnsafeGraph(child, path)) return true;
            path.Remove(node);
            return false;
        }
    }

    private static Factory? BindFactory(IMethodSymbol method, INamedTypeSymbol type, List<Field> fields,
        SemanticModel semantic)
    {
        if (method is not { IsStatic: true, IsGenericMethod: false, IsAsync: false, Name: "Create",
                DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None } ||
            !SymbolEqualityComparer.Default.Equals(type, method.ReturnType) ||
            method.Parameters.Length != fields.Count || method.GetAttributes().Length != 1 ||
            method.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() is not MethodDeclarationSyntax declaration ||
            method.Parameters.Any(p => p.RefKind != RefKind.None || p.IsOptional || p.IsParams ||
                p.GetAttributes().Length != 0 || p.Name == "context" || p.Name.StartsWith("__", StringComparison.Ordinal)))
            return null;
        var formals = new List<string>();
        for (int i = 0; i < fields.Count; i++)
        {
            var p = method.Parameters[i];
            if (p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) != fields[i].Type ||
                p.NullableAnnotation == NullableAnnotation.Annotated) return null;
            formals.Add($"{fields[i].Type} @{p.Name}");
        }
        string signature = string.Join(", ", formals);
        if (method.IsPartialDefinition && method.PartialImplementationPart is null)
            return new(signature, method.Parameters.Select(p => "@" + p.Name).ToArray(), true);

        // Rebuild from symbols. No copying syntax, reordering named arguments, implicit conversions,
        // extension methods, omitted/caller-info arguments or uncontrolled evaluation order.
        var expression = declaration.ExpressionBody?.Expression ??
            (declaration.Body?.Statements is [ReturnStatementSyntax r] ? r.Expression : null);
        if (expression is null || semantic.GetOperation(expression) is not IObjectCreationOperation
            { Initializer: null, Constructor: { } ctor } creation ||
            !SymbolEqualityComparer.Default.Equals(ctor.ContainingType, type) || creation.Arguments.Length != fields.Count)
            return null;
        var arguments = new List<string>();
        foreach (var a in creation.Arguments)
        {
            if (a.IsImplicit || a.Parameter?.Ordinal != arguments.Count) return null;
            if (a.Value is IParameterReferenceOperation p)
                arguments.Add("@" + p.Parameter.Name);
            else if (a.Value is IInvocationOperation
                {
                    Instance: IParameterReferenceOperation text, Arguments.Length: 0,
                    TargetMethod: { Name: "Trim", ContainingType.SpecialType: SpecialType.System_String }
                })
                arguments.Add($"@{text.Parameter.Name}.Trim()");
            else if (a.Value is IInvocationOperation
                {
                    TargetMethod: { IsStatic: true, IsGenericMethod: false, Parameters: [{ RefKind: RefKind.None }] } helper,
                    Arguments: [{ IsImplicit: false, Value: IParameterReferenceOperation arg }]
                } && SymbolEqualityComparer.Default.Equals(type, helper.ContainingType) &&
                type.GetMembers(helper.Name).Length == 1 && helper.GetAttributes().Length == 0 &&
                !helper.IsExtensionMethod && helper.RefKind == RefKind.None)
                arguments.Add($"{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.@{helper.Name}(@{arg.Parameter.Name})");
            else return null;
        }
        return new(signature, arguments.ToArray(), false);
    }
}
