using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Resolve consumer usages and declarations independently. XML IDs include the overload,
// but not the assembly: a match also has to come from the selected package.
internal static class Bindings
{
    private sealed record Hit(string Package, string Id, string File, int Line, string Kind, string Project);

    internal static void Run(string directory)
    {
        InventoryChecks.Run();
        var packages = File.ReadAllLines(Path.Combine(directory, "packages.txt")).ToHashSet(StringComparer.Ordinal);
        // MSBuild has finished this graph. Share immutable metadata only until this scan ends.
        var references = new Dictionary<string, MetadataReference>(StringComparer.Ordinal);
        int requests = 0;
        MetadataReference Resolve(string fullPath)
        {
            requests++;
            if (!references.TryGetValue(fullPath, out var reference))
            {
                reference = MetadataReference.CreateFromFile(fullPath);
                references.Add(fullPath, reference);
            }
            return reference;
        }

        var hits = new HashSet<Hit>();
        foreach (var path in Directory.GetFiles(directory, "*.inputs.json").Order(StringComparer.Ordinal))
        {
            var compilation = TraceAnalysis.Load(path, Resolve);
            var project = compilation.Assembly.Name;
            void Add(ISymbol symbol, Location location, string kind)
            {
                if (symbol.GetDocumentationCommentId() is not { } id) return;
                // Razor uses #line for the original source. Discard unmapped generator output.
                var span = location.GetMappedLineSpan();
                var relative = Path.GetRelativePath(Environment.CurrentDirectory, span.Path).Replace('\\', '/');
                if (!(relative.StartsWith("src/", StringComparison.Ordinal) ||
                      relative.StartsWith("examples/", StringComparison.Ordinal) ||
                      relative.StartsWith("tests/", StringComparison.Ordinal) ||
                      relative.StartsWith("site/", StringComparison.Ordinal) ||
                      relative.StartsWith("eng/", StringComparison.Ordinal) ||
                      relative.StartsWith("website/", StringComparison.Ordinal))) return;
                hits.Add(new(symbol.ContainingAssembly.Name, id, relative, span.StartLinePosition.Line + 1, kind, project));
            }

            void Declare(INamespaceOrTypeSymbol container)
            {
                foreach (var member in container.GetMembers())
                {
                    if (member is INamespaceSymbol ns) { Declare(ns); continue; }
                    if (member.DeclaredAccessibility != Accessibility.Public) continue;
                    foreach (var location in member.Locations.Where(l => l.IsInSource))
                        Add(member, location, "source");
                    if (member is INamedTypeSymbol type) Declare(type);
                }
            }

            if (packages.Contains(project))
            {
                Declare(compilation.Assembly.GlobalNamespace);
                continue;
            }

            foreach (var tree in compilation.SyntaxTrees)
            {
                if (!File.Exists(tree.FilePath) ||
                    (tree.FilePath.StartsWith("../", StringComparison.Ordinal)
                     && !tree.FilePath.EndsWith("_razor.g.cs", StringComparison.Ordinal))) continue;
                var model = compilation.GetSemanticModel(tree);
                void Usage(ISymbol symbol, SyntaxNode node, string kind)
                {
                    if (symbol is IMethodSymbol { AssociatedSymbol: { } property }) symbol = property;
                    var target = symbol.OriginalDefinition;
                    if (!packages.Contains(target.ContainingAssembly.Name)) return;
                    Add(target, node.GetLocation(), kind);
                    if (target is not INamedTypeSymbol && target.ContainingType is { } owner)
                        Add(owner, node.GetLocation(), kind is "call" or "constant" ? "owner" : "type");
                }
                Inventory.CollectBindings(model, assembly => packages.Contains(assembly.Name), Usage);
                if (tree.FilePath.EndsWith("_razor.g.cs", StringComparison.Ordinal))
                    RazorParameters(model, Usage);
                else
                    UsingDeclarations(model, Usage);
            }
        }
        Console.WriteLine($"API metadata: {requests} references, {references.Count} distinct paths read.");
        File.WriteAllText(Path.Combine(directory, "bindings.json"), JsonSerializer.Serialize(hits));
    }

    private static void RazorParameters(SemanticModel model, Action<ISymbol, SyntaxNode, string> usage)
    {
        // Razor lowers bound attributes to AddComponentParameter(..., nameof(Component.Property), ...).
        // A plain nameof in an application, or a string in a dictionary, is not a binding.
        foreach (var call in model.SyntaxTree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.ArgumentList.Arguments is not [_, { Expression: InvocationExpressionSyntax
                    { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } name }, _] ||
                model.GetSymbolInfo(call).Symbol is not IMethodSymbol { Name: "AddComponentParameter" } method ||
                method.ContainingType.ToDisplayString() != "Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder" ||
                name.ArgumentList.Arguments.Single().Expression is not MemberAccessExpressionSyntax member ||
                model.GetSymbolInfo(member).Symbol is not IPropertySymbol property) continue;
            usage(property, member.Name, "parameter");
            if (property.Type.TypeKind == TypeKind.Delegate) usage(property.Type, member.Name, "type");
        }
    }

    private static void UsingDeclarations(SemanticModel model, Action<ISymbol, SyntaxNode, string> usage)
    {
        var dispose = model.Compilation.GetSpecialType(SpecialType.System_IDisposable).GetMembers("Dispose").Single();
        foreach (var declaration in model.SyntaxTree.GetRoot().DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            if (!declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword) || declaration.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword)) continue;
            foreach (var variable in declaration.Declaration.Variables)
                if (model.GetDeclaredSymbol(variable) is ILocalSymbol local &&
                    local.Type.FindImplementationForInterfaceMember(dispose) is IMethodSymbol method)
                    usage(method, variable, "using");
        }
    }
}
