using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Compile each negative with the same Shared<T> as the actual application.
// Verify that refusing a query never leaves a differential plan behind.
internal static class AggregateProbe
{
    public static int Run(MetadataReference[] references)
    {
        using var reader = new StreamReader(typeof(AggregateProbe).Assembly.GetManifestResourceStream("Shared.cs")!);
        var shared = CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.Linq;\n"
            + reader.ReadToEnd());
        int failures = 0, rejected = 0;
        void Refuse(string name, string selector, string extra = "", string members = ";", string reason = "PURE001")
        {
            var tree = CSharpSyntaxTree.ParseText($$"""
                internal readonly record struct Line(decimal Price, int Quantity) {{members}}
                internal readonly record struct Order(Shared<Line> Lines, int Rate);
                [Derive] internal static partial class Pricing
                {
                    public static decimal Total(Order order) => order.Lines.Sum(x => {{selector}});
                }
                {{extra}}
                """);
            var input = CSharpCompilation.Create(name, [shared, tree], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var driver = CSharpGeneratorDriver.Create(new PurityGenerator(), new DeriveGenerator())
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (diagnostics is [{ Severity: DiagnosticSeverity.Error } d] && d.Id == reason && errors.Length == 0 &&
                driver.GetRunResult().Results.All(r => r.Exception == null &&
                    r.GeneratedSources.All(s => !s.HintName.EndsWith(".Sum.g.cs", StringComparison.Ordinal))))
                rejected++;
            else
            {
                failures++;
                Console.Error.WriteLine($"{name}: expected {reason}, no plan. Got [{string.Join(", ", diagnostics.Concat(errors))}]");
            }
        }

        Refuse("Clock", "x.Price + Environment.TickCount");
        Refuse("CapturedTax", "x.Price * order.Rate");
        Refuse("ImpureHelper", "Tax.Apply(x)",
            "static class Tax { static int n; public static decimal Apply(Line x) => x.Price * ++n; }");
        Refuse("ImpureGetter", "x.Amount", members: "{ public decimal Amount => Price * Environment.TickCount; }");
        Refuse("ShadowedSum", "x.Price * x.Quantity",
            "static class Custom { public static decimal Sum(this Shared<Line> rows, Func<Line, decimal> f) => 99m; }",
            reason: "DEP001");
        Console.WriteLine($"Aggregates refused without a cache: {rejected}, failures {failures}");
        return failures;
    }
}
