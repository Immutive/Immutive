using Immutive.StructuralView.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class RowIndexContracts
{
    private sealed class Options(string name, string? setting) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = setting ?? "";
            return key == name && setting != null;
        }
    }

    private sealed class Configuration(string? mode, string? choice) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options("build_property.ImmutiveOptimizeEditingV1", mode);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            new Options("immutive_optimize", tree.FilePath == "Model.cs" ? choice : "off");
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => throw new NotSupportedException();
    }

    internal static void Verify(MetadataReference[] references, CSharpParseOptions options)
    {
        const string model = """
            using Immutive.StructuralView;
            using System.Collections.Immutable;
            [GenerateStructureSchema("order"), GenerateStructureEdits]
            public sealed record Order(ImmutableArray<Line> Lines);
            """;
        const string rows = """
            using Immutive.StructuralView;
            public sealed record Line([property: StructureSchemaKey] int Id, int Units);
            """;
        var plain = Generate("off");
        Require(plain.Contains("scope.Rows<") && !plain.Contains("IndexedRows"), plain);
        Require(Generate("") == plain && Generate("unknown") == plain, "unsupported build mode must disable indexing");
        Require(Generate(null, "off") == plain && Generate("auto", "OfF") == plain &&
            Generate("explain", "off") == plain, "disabled model changed");
        var automatic = Generate(null);
        Require(automatic.Contains("scope.IndexedRows<") && !automatic.Contains("// Optimize"), automatic);
        Require(Generate("auto") == automatic, "standalone editing must select the same binding as auto");
        Require(Generate("auto", "on") == automatic, "only off should exclude this model");
        var explained = Generate("explain");
        Require(explained.Contains("scope.IndexedRows<") && explained.Contains("// Optimize Lines: selected"), explained);

        Skipped("requires ImmutableArray", root: model.Replace("ImmutableArray<", "System.Collections.Generic.IReadOnlyList<"));
        Skipped("requires a table directly on the model", root: model.Replace("Order(ImmutableArray",
            "Order(Batch Data); public sealed record Batch(ImmutableArray"));
        Skipped("model also appears below the root", root: model.Replace("ImmutableArray<Line>",
            "[property: StructureSchemaKey] int Id, ImmutableArray<Order>"));
        Skipped("scalar list", root: model.Replace("<Line>", "<int>"));
        Skipped("missing key member slot", items: rows.Replace("[property: StructureSchemaKey] int Id, int Units);",
            "int Units) { [StructureSchemaKey, StructureSchemaIgnore] public int Id => Units; }"));
        const string positional = "requires a positional int key";
        Skipped(positional, items: rows.Replace("int Id", "long Id"));
        Skipped(positional, items: rows.Replace("sealed record", "sealed partial record"));
        Skipped(positional, items: rows.Replace("[property: StructureSchemaKey] int Id, int Units);",
            "int Units) { [StructureSchemaKey] public int Id => System.Environment.TickCount; }"));
        Skipped(positional, items: """
            using Immutive.StructuralView;
            public sealed record Line(int Id, int Units)
            {
                [StructureSchemaKey] public int Id { get => System.Environment.TickCount; init { } }
            }
            """);
        Skipped(positional, items: """
            using Immutive.StructuralView;
            public record Parent { public virtual int Id => 1; }
            public sealed record Line(int Units) : Parent
            {
                [StructureSchemaKey] public override int Id => Units;
                [StructureFactory] public static Line Make(Line original, int units) => original with { Units = units };
            }
            """);
        // A project reference can expose a declaration tree even though it belongs to another compilation.
        var library = CSharpCompilation.Create("OrderLines", [CSharpSyntaxTree.ParseText(rows, options, "Rows.cs")],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Skipped(positional, external: library.ToMetadataReference());
        using var image = new MemoryStream();
        var emitted = library.Emit(image);
        Require(emitted.Success, string.Join("\n", emitted.Diagnostics));
        Skipped(positional, external: MetadataReference.CreateFromImage(image.ToArray()));
        // A real member selects the non-extension schema entry point, which compiles under C# 13.
        Skipped("requires C# 14", root: model.Replace("Lines);", "Lines) { private static int StructureFields => 1; }"),
            language: LanguageVersion.CSharp13);
        Skipped("Editing does not provide IndexedRows", legacy: true);

        void Skipped(string reason, string root = model, string items = rows,
            LanguageVersion language = LanguageVersion.CSharp14, bool legacy = false, MetadataReference? external = null)
        {
            var generated = Generate("explain", root: root, items: items, language: language, legacy: legacy, external: external);
            Require(generated.Contains("scope.Rows<") && !generated.Contains("scope.IndexedRows<") &&
                generated.Contains("// Optimize Lines: skipped - " + reason), reason + "\n" + generated);
        }

        string Generate(string? mode, string? choice = null, string root = model, string items = rows,
            LanguageVersion language = LanguageVersion.CSharp14, bool legacy = false, MetadataReference? external = null)
        {
            var parse = options.WithLanguageVersion(language);
            var libraries = references;
            var settings = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
            if (legacy)
            {
                // Model the capability boundary without downloading or executing another version.
                const string name = "Immutive.StructuralView.Editing";
                var core = references.Where(r => Path.GetFileNameWithoutExtension(r.Display) != name).ToArray();
                var earlier = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText("""
                    namespace Immutive.StructuralView { public sealed class GenerateStructureEditsAttribute : System.Attribute { } }
                    namespace Immutive.StructuralView.Editing { public sealed class EditScope<T> { } }
                    """, parse)], core, settings);
                libraries = [.. core, earlier.ToMetadataReference()];
            }
            var compilation = CSharpCompilation.Create("Orders", [CSharpSyntaxTree.ParseText(root, parse, "Model.cs")],
                libraries, settings);
            compilation = external == null
                ? compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(items, parse, "Rows.cs"))
                : compilation.AddReferences(external);
            GeneratorDriver driver = CSharpGeneratorDriver.Create([new StructureSchemaGenerator().AsSourceGenerator()],
                parseOptions: parse, optionsProvider: new Configuration(mode, choice));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
            // The earlier surface only contains the two declarations inspected during generation.
            var errors = diagnostics.Concat((legacy ? compilation : updated).GetDiagnostics())
                .Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Require(errors.Length == 0, string.Join("\n", errors.AsEnumerable()));
            return driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith(".Editing.g.cs")).ToString();
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
