using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class References
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        int passed = 0;
        const string good = "x * 2", bad = "x * System.Environment.TickCount";
        var source = Compile("Domain", good);
        var image = Emit(source);
        var newer = Emit(Compile("Domain", bad));
        var id = ((AssemblyMetadata)image.GetMetadata()).GetModules().Single().GetModuleVersionId();
        var pin = $"[assembly: AssumePure(typeof(Cost), nameof(Cost.Price), typeof(int), ModuleVersionId = \"{id:D}\")]";
        var conditional = $"[assembly: AssumePureWhen(typeof(Cost), nameof(Cost.Price), typeof(int), ModuleVersionId = \"{id:D}\", WhenParameter = \"x\", Is = 1)]";
        await Check(source.ToMetadataReference(), "");
        await Check(Compile("Domain", bad).ToMetadataReference(), "", "PURE001");
        await Check(Compile("Domain", "20 / x").ToMetadataReference(), "", "PURE002");
        await Check(Compile("Domain", "System.Math.Sign(x)").ToMetadataReference(), "", "PURE003");
        await Check(Compile("Domain", good, "").ToMetadataReference(), "", "PURE003");
        await Check(Compile("Domain", good, "[Impure]").ToMetadataReference(), "", "PURE001");
        await Check(image, "", "PURE003"); // A binary marker alone proves nothing.
        await Check(newer, "", "PURE003");
        await Check(image, pin, "PURE005");
        var facade = Emit(Compile("Domain", good), metadataOnly: true);
        var facadeId = ((AssemblyMetadata)facade.GetMetadata()).GetModules().Single().GetModuleVersionId();
        await Check(facade, pin.Replace(id.ToString(), facadeId.ToString()), "PURE003", "PURE004");
        await Check(newer, pin, "PURE003", "PURE004");
        await Check(image, pin.Replace(id.ToString(), "bad-id"), "PURE003", "PURE004");
        await Check(source.ToMetadataReference(), pin, "PURE004");
        await Check(image, conditional, "PURE005");
        await Check(newer, conditional, "PURE003", "PURE004");
        await Check(image, conditional + "\n" + conditional.Replace("Is = 1", "Is = 2").Replace(id.ToString(), "bad-id"),
            "PURE003", "PURE004", "PURE004");
        await Check(image, pin, "PURE005");
        await Check(source.ToMetadataReference(), "");
        Console.WriteLine($"PASS Purity referenced project and DLL contracts ({passed} cases)");

        CSharpCompilation Compile(string name, string expression, string marker = "[Pure]", MetadataReference? reference = null)
        {
            string text = reference == null
                ? $"using Immutive.Purity; public static class Cost {{ {marker} public static int Price(int x) => {expression}; }}"
                : $"using Immutive.Purity; {expression}\nstatic class Total {{ [Pure] static int Get() => Cost.Price(1); }}";
            var input = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(text, path: name + ".cs")],
                framework, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
            if (reference != null) input = input.AddReferences(reference);
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(input,
                out var result, out var generated);
            var errors = result.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated);
            if (errors.Any()) throw new Exception(string.Join(", ", errors));
            return (CSharpCompilation)result;
        }

        static PortableExecutableReference Emit(CSharpCompilation source, bool metadataOnly = false)
        {
            using var stream = new MemoryStream();
            var result = source.Emit(stream, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(
                metadataOnly: metadataOnly, includePrivateMembers: !metadataOnly));
            if (!result.Success) throw new Exception(string.Join(", ", result.Diagnostics));
            return MetadataReference.CreateFromImage(stream.ToArray());
        }

        async Task Check(MetadataReference reference, string declaration, params string[] expected)
        {
            var consumer = Compile("Client", declaration, reference: reference);
            var diagnostics = await consumer.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (!diagnostics.Select(d => d.Id).Order().SequenceEqual(expected) ||
                diagnostics.Any(d => d.Location.SourceTree?.FilePath != "Client.cs" ||
                    d.Id != "PURE004" && d.Location.SourceTree.GetText().ToString(d.Location.SourceSpan) != "Cost.Price(1)"))
                throw new Exception($"Reference case {passed + 1} {declaration}: expected {string.Join(", ", expected)}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
