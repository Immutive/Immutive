using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Reuse the exact same method at every vertex. This exercises many wires,
// not a C# expression whose syntax is thousands of calls deep.
internal static class Chain
{
    public static void Run(int n, MetadataReference core)
    {
        var graph = new StringBuilder("flowchart LR\nSeed[/Seed/] -->|x| N1[F]\n");
        for (int i = 2; i <= n; i++) graph.AppendLine($"N{i - 1} -->|x| N{i}[F]");
        graph.AppendLine($"N{n} --> Answer([Answer])");

        const string source = """
            internal static partial class Invoice
            {
                private static decimal F(decimal x) => x + 1m;
            }

            // Only integral inputs with scale zero are used in this test.
            internal static class MoneySum
            {
                public static bool Identical(decimal x, decimal y) => x == y;
            }

            internal static class Test
            {
                public static (decimal, decimal, int, int) Run()
                {
                    int changed = 0, unchanged = 0;
                    var a = Invoice.Capture(new Invoice.Input(1m));
                    var b = a.Update(new Invoice.Input(2m), (_, ran, diff) => { if (ran && diff) changed++; });
                    var c = b.Update(new Invoice.Input(2m), (_, ran, diff) => { if (!ran && !diff) unchanged++; });
                    if (c.Answer != b.Answer) throw new System.Exception();
                    return (a.Answer, b.Answer, changed, unchanged);
                }
            }
            """;
        var input = CSharpCompilation.Create($"Chain{n}", [CSharpSyntaxTree.ParseText(source)], [core],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        var driver = CSharpGeneratorDriver.Create([new FlowGenerator().AsSourceGenerator()], [new Diagram(graph.ToString())])
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        if (diagnostics.Length != 0) throw new Exception(string.Join("\n", diagnostics));
        var plan = driver.GetRunResult().GeneratedTrees.Single().GetText().ToString();
        using var image = new MemoryStream();
        var result = output.Emit(image);
        if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
        image.Position = 0;
        var test = AssemblyLoadContext.Default.LoadFromStream(image).GetType("Test")!;
        var run = test.GetMethod("Run")!.CreateDelegate<Func<(decimal, decimal, int, int)>>();
        var (a, b, changed, unchanged) = run();
        if (a != n + 1 || b != n + 2 || changed != n || unchanged != n)
            throw new Exception($"Unexpected output at {n} stages");
        Console.WriteLine($"Chain {n}: {plan.Length} chars, {Encoding.UTF8.GetByteCount(plan)} UTF-8 bytes; " +
            $"capture {a}, update {b}, changed {changed}, skipped on repeat {unchanged}");
    }
}
