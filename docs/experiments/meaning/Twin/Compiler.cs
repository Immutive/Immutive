using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

internal delegate (decimal Screen, bool Desk, string Ran, string Changed)
    Update(int units, decimal discount, decimal rate, decimal limit);
internal record Plan(string Chart, string Generated, Update Edit);

internal static class Compiler
{
    public static string Read(string name)
    {
        using var reader = new StreamReader(typeof(Compiler).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private static readonly Compilation Base = Prepare();
    private static Compilation Prepare()
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
                "System.Collections.dll" or "System.Linq.dll" or "System.Threading.Tasks.Parallel.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        string[] files = ["Pricing.cs", "Shared.cs", "MoneySum.cs", "Running.cs", "Changes.cs"];
        var input = CSharpCompilation.Create("Base",
            [CSharpSyntaxTree.ParseText("global using System; global using System.Linq; global using System.Collections.Generic;"),
             ..files.Select(path => CSharpSyntaxTree.ParseText(Read(path), path: path))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        CSharpGeneratorDriver.Create(new DeriveGenerator()).RunGeneratorsAndUpdateCompilation(input,
            out var output, out var diagnostics);
        Check(diagnostics.Concat(output.GetDiagnostics()));
        return output;
    }

    public static Plan Compile(string name, string? code = null, string? diagram = null, string? formulas = null)
    {
        if ((code == null) == (diagram == null)) throw new ArgumentException("Choose one source of wiring.");
        var input = Base.WithAssemblyName(name)
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(formulas ?? Read("Invoice.cs"), path: "Invoice.cs"));
        Wiring? wiring = null;
        if (code != null)
        {
            input = input.AddSyntaxTrees(CSharpSyntaxTree.ParseText(code, path: "Quote.cs"));
            Check(input.GetDiagnostics());
            wiring = Wiring.From(input);
            diagram = wiring.Chart;
        }
        var driver = CSharpGeneratorDriver.Create([new FlowGenerator().AsSourceGenerator()], [new Chart(diagram!)])
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        Check(diagnostics);
        var tree = driver.GetRunResult().GeneratedTrees.Single();
        // Reordering pure calls can still change which exception is observed.
        if (wiring != null)
        {
            var order = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Select(x => x.Identifier.ValueText).Where(x => x.StartsWith("__run", StringComparison.Ordinal))
                .Select(x => x["__run".Length..]);
            if (!wiring.CallOrder.SequenceEqual(order))
                throw new InvalidDataException("The generated order would reorder C# calls.");
        }
        var harness = (code == null ? "" : "#define CHECK_DIRECT\n") + Read("Run.cs");
        using var stream = new MemoryStream();
        var result = output.AddSyntaxTrees(CSharpSyntaxTree.ParseText(harness, path: "Run.cs")).Emit(stream);
        Check(result.Diagnostics);
        stream.Position = 0;
        var edit = AssemblyLoadContext.Default.LoadFromStream(stream)
            .GetType("Run")!.GetMethod("Edit")!.CreateDelegate<Update>();
        return new(diagram!, tree.GetText().ToString(), edit);
    }

    private static void Check(IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var d in diagnostics)
            if (d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785")
                throw new InvalidDataException(d.ToString());
    }

    private sealed class Chart(string content) : AdditionalText
    {
        public override string Path => "Invoice.mmd";
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content);
    }
}
