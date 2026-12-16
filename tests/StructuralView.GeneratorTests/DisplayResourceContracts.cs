using Immutive.StructuralView.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

internal static class DisplayResourceContracts
{
    private sealed class Translation(string path, string xml) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(xml);
    }

    internal static void Verify(MetadataReference[] references, CSharpParseOptions options)
    {
        const string header = """
            using Immutive.StructuralView;
            [assembly: StructureDisplayResource(typeof(Labels), KeyPattern = "{Member}")]
            public static class Labels { }
            [GenerateStructureSchema("A")] public record A(int Amount);
            """;
        const string model = """
            [GenerateStructureSchema("B")] public record B(int Amount);
            """;
        const string translated = "<root><data name='Amount'><value>Amount</value></data></root>";
        var neutral = new Translation("Texts/Labels.resx", translated);
        VerifySource(header, null, neutral, new Translation("Texts/Labels.fr.resx", "<root/>"));
        VerifySource(header + model, "StructureDisplayResourceKey");
        VerifySource(header + model.Replace("int Amount", "[property: StructureDisplayResourceKey(\"Amount\")] int Amount"), null, neutral);
        VerifySource(header.Replace("{Member}", "{Invalid}"), "Invalid");
        VerifySource(header.Replace("{Member}", "{Type"), "翻訳キー");
        VerifySource(header.Replace("int Amount", "[property: StructureDisplay(Flatten = true)] int Amount"), "Flatten");
        VerifySource(header.Replace("int Amount", "[property: StructureDisplay(FlattenSeparatorKey = \"Join\")] int Amount"), "Flatten");
        VerifySource(header.Replace("int Amount", "[property: StructureDisplay(CollectionDisplay = StructureCollectionDisplay.List)] int Amount"), "List");
        VerifySource(header.Replace("int Amount", "[property: StructureDisplayResourceKey(\"X\"), StructureDisplayName(\"Y\")] int Amount"), "同時");
        VerifySource(header, "Amount", new Translation("Labels.resx", "<root/>"));
        VerifySource(header, "Amount", new Translation("Labels.resx", translated.Replace(">Amount<", ">  <")));
        VerifySource(header, "複数", neutral, new Translation("Other/Labels.resx", "<root/>"));
        VerifySource(header, "解析", new Translation("Labels.resx", "<root>"));
        VerifySource(header, "解析", new Translation("Labels.resx", "<!DOCTYPE root [<!ENTITY x 'sample'>]><root/>"));
        VerifySource(header.Replace("int Amount", "Details Amount") + " public record Details(int Cost);", "Cost", neutral);
        VerifySource(header.Replace("int Amount", "Kind Amount") + " public enum Kind { Special }", "Special", neutral);
        VerifySource(header.Replace("int Amount", "Kind[][] Amount") + " public enum Kind { Special }", "Special", neutral);
        const string keyOnly = """
            using Immutive.StructuralView;
            public static class Labels { }
            [StructureDisplayResource(typeof(Labels))] public enum Kind { Special }
            public record Rate([property: StructureSchemaKey, StructureSchemaIgnore] Kind Id, int Price);
            [GenerateStructureSchema("rates")] public record Rates(Rate[] Items);
            """;
        VerifySource(keyOnly, "Kind_Special", neutral);
        VerifySource(keyOnly.Replace("StructureSchemaKey, ", ""), null, neutral);
        VerifySource(header.Replace("int Amount", "[property: StructureDisplay(Flatten = true, FlattenSeparatorKey = \"Join\")] Details Amount")
            + " public record Details([property: StructureDisplayName(\"Cost\")] int Cost);", "Join", neutral);

        void VerifySource(string source, string? expected, params AdditionalText[] files)
        {
            var compilation = CSharpCompilation.Create("Translations",
                [CSharpSyntaxTree.ParseText(source, options)], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create([new StructureSchemaGenerator().AsSourceGenerator()],
                additionalTexts: files, parseOptions: options);
            driver.RunGeneratorsAndUpdateCompilation(compilation, out var result, out var diagnostics);
            var errors = diagnostics.Concat(result.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (diagnostics.Any(d => d.Id == "CS8785") || (expected is null ? errors.Length != 0 :
                !errors.Any(d => d.Id == "SVGEN003" && d.GetMessage().Contains(expected, StringComparison.Ordinal))))
                throw new InvalidOperationException($"{source}\n{expected}\n{string.Join("\n", diagnostics.Concat(errors))}");
        }
    }
}
