using Immutive.StructuralView.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Immutive.StructuralView.Checks;

public sealed class GeneratorChecks
{
    [Fact]
    public void KeyEditsInvalidateGeneratedSourceAndDiagnostics()
    {
        // Reuse a single driver across edits, as a consumer's editor can.
        var options = new CSharpParseOptions(LanguageVersion.CSharp14);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(typeof(StructureSchema).Assembly.Location)
            .Distinct().Select(file => MetadataReference.CreateFromFile(file));
        var input = CSharpCompilation.Create("OrderConsumer", references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new StructureSchemaGenerator().AsSourceGenerator()],
            parseOptions: options);

        const string key = "[property: StructureSchemaKey]";
        var initial = Run(key, "");
        Assert.Empty(initial.Diagnostics);
        var invalid = Run(key, key);
        Assert.Empty(invalid.GeneratedTrees);
        Assert.Equal("SVGEN003", Assert.Single(invalid.Diagnostics).Id);
        var edited = Run("", key);
        Assert.Empty(edited.Diagnostics);
        var expected = Assert.Single(initial.GeneratedTrees).ToString();
        Assert.NotEqual(expected, Assert.Single(edited.GeneratedTrees).ToString());
        Assert.Equal(expected, Assert.Single(Run(key, "").GeneratedTrees).ToString());

        GeneratorDriverRunResult Run(string id, string code)
        {
            var source = $$"""
                using Immutive.StructuralView;
                [GenerateStructureSchema("order")]
                public sealed record Order(Line[] Lines);
                public sealed record Line({{id}} int Id, {{code}} int Code, decimal Price);
                """;
            var tree = CSharpSyntaxTree.ParseText(source, options, path: "Order.cs");
            input = input.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
            driver = driver.RunGeneratorsAndUpdateCompilation(input, out var updated, out _);
            Assert.DoesNotContain(updated.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return driver.GetRunResult();
        }
    }
}
