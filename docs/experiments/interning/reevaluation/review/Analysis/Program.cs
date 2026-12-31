using Immutive.Immutability;
using Immutive.Interning;
using Immutive.Interning.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Append(typeof(InterningContext).Assembly.Location).Distinct()
    .Select(p => MetadataReference.CreateFromFile(p));
var baseline = CSharpCompilation.Create("Check", references: refs,
    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
foreach (var (fields, expected) in new[] {
    ("string? Code, decimal Cost, double Sample, long Id, int Rate, bool Ready, float Value", "ok"),
    ("int[] Items", "IMM001"),
    ("object External", "IMM002")
})
{
    var input = CSharpSyntaxTree.ParseText($$"""
        #nullable enable
        using Immutive.Immutability;
        using Immutive.Interning;
        [Immutable, Internable] public sealed partial record Test({{fields}});
        [Immutable, Internable] public sealed partial record Parent(Test? Left, Test? Right);
        """);
    var driver = CSharpGeneratorDriver.Create(new MarkerGenerator().AsSourceGenerator(),
        new InternGenerator().AsSourceGenerator());
    driver.RunGeneratorsAndUpdateCompilation(baseline.AddSyntaxTrees(input), out var compiled, out var diagnostics);
    var issues = await compiled.WithAnalyzers([new ImmutabilityAnalyzer()]).GetAnalyzerDiagnosticsAsync();
    Console.WriteLine($"{expected} -> {string.Join(',', issues.Select(d => d.Id))} / {string.Join(',', diagnostics.Select(d => d.Id))}");
    if (compiled.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error) ||
        issues.Any(d => d.Id == "AD0001") || (expected == "ok"
            ? !issues.IsEmpty || !diagnostics.IsEmpty
            : !issues.Any(d => d.Id == expected) || diagnostics.Count(d => d.Id == "INTERN001") != 2))
        throw new Exception(string.Join("\n", compiled.GetDiagnostics().Concat(issues).Concat(diagnostics)));
}
