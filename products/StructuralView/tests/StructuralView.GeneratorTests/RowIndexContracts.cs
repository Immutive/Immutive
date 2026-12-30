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
            using Immutive.Immutability;
            using System.Collections.Immutable;
            [Immutable, GenerateStructureSchema("order"), GenerateStructureEdits]
            public sealed record Order(ImmutableArray<Line> Lines);
            """;
        const string rows = """
            using Immutive.StructuralView;
            using Immutive.Immutability;
            [Immutable] public sealed record Line([property: StructureSchemaKey] int Id, int Units);
            namespace Immutive.Immutability { internal sealed class ImmutableAttribute : System.Attribute { } }
            """;
        var plain = Generate(null);
        Require(plain.Contains("scope.Rows<") && !plain.Contains("IndexedRows"), plain);
        Require(Generate("off") == plain && Generate("auto", "OfF") == plain &&
            Generate("explain", "off") == plain, "disabled model changed");
        var automatic = Generate("auto");
        Require(automatic.Contains("scope.IndexedRows<") && !automatic.Contains("// Optimize"), automatic);
        Require(Generate("auto", "on") == automatic, "only off should exclude this model");
        var explained = Generate("explain");
        Require(explained.Contains("scope.IndexedRows<") && explained.Contains("// Optimize Lines: selected"), explained);

        Skipped("model requires [Immutable]", root: model.Replace("Immutable, Generate", "Generate"));
        Skipped("row requires [Immutable]", items: rows.Replace("[Immutable]", ""));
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
        Skipped(positional, items: rows.Replace("[Immutable] public sealed record Line([property: StructureSchemaKey] int Id, int Units);", """
            public record Parent { public virtual int Id => 1; }
            [Immutable] public sealed record Line(int Units) : Parent
            {
                [StructureSchemaKey] public override int Id => Units;
                [StructureFactory] public static Line Make(Line original, int units) => original with { Units = units };
            }
            """));
        // A real member selects the non-extension schema entry point, which compiles under C# 13.
        Skipped("requires C# 14", root: model.Replace("Lines);", "Lines) { private static int StructureFields => 1; }"),
            language: LanguageVersion.CSharp13);
        Skipped("Editing does not provide IndexedRows", legacy: true);

        void Skipped(string reason, string root = model, string items = rows,
            LanguageVersion language = LanguageVersion.CSharp14, bool legacy = false)
        {
            var generated = Generate("explain", root: root, items: items, language: language, legacy: legacy);
            Require(generated.Contains("scope.Rows<") && !generated.Contains("scope.IndexedRows<") &&
                generated.Contains("// Optimize Lines: skipped - " + reason), reason + "\n" + generated);
        }

        string Generate(string? mode, string? choice = null, string root = model, string items = rows,
            LanguageVersion language = LanguageVersion.CSharp14, bool legacy = false)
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
            var compilation = CSharpCompilation.Create("Orders",
                [CSharpSyntaxTree.ParseText(root, parse, "Model.cs"), CSharpSyntaxTree.ParseText(items, parse, "Rows.cs")],
                libraries, settings);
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
