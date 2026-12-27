using System.Reflection;
using Immutive.Invariants.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(f => Path.GetFileName(f).StartsWith("System.", StringComparison.Ordinal))
    .Append(typeof(Immutive.Invariants.InvariantAttribute).Assembly.Location)
    .Select(f => MetadataReference.CreateFromFile(f)).ToArray();
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
SyntaxTree Parse(string text) => CSharpSyntaxTree.ParseText(text);
string Load(string name)
{
    using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
    return reader.ReadToEnd();
}

var model = Load("Delivery");
var imports = Parse("global using System; global using System.Linq;");
foreach (var option in new[] { "A", "B" })
{
    IIncrementalGenerator updates = option == "A" ? new Updates() : new TypedUpdates.Generator();
    GeneratorDriver driver = CSharpGeneratorDriver.Create(
        generators: [new Factory().AsSourceGenerator(), updates.AsSourceGenerator()],
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
    var unrelated = Parse("class Other { }");
    var original = Parse(model);
    var adapter = Parse(Load(option));
    var input = CSharpCompilation.Create("Example", [imports, original, adapter, unrelated], references, options);
    Dictionary<(int Generator, string Name), string> previous = new();
    void Check(string step, int factoryChanges, int updateChanges)
    {
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        var errors = diagnostics.Concat(output.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors.AsEnumerable()));
        var results = driver.GetRunResult().Results;
        for (var i = 0; i < results.Length; i++)
        {
            var generated = results[i].GeneratedSources;
            var reasons = results[i].TrackedOutputSteps.SelectMany(x => x.Value)
                .SelectMany(x => x.Outputs).Select(x => x.Reason).ToArray();
            var changed = 0;
            foreach (var source in generated)
            {
                var key = (i, source.HintName);
                var text = source.SourceText.ToString();
                if (!previous.TryGetValue(key, out var old) || old != text) changed++;
                previous[key] = text;
            }
            var generator = i == 0 ? "Factory" : "Update";
            var counts = string.Join(" ", reasons.GroupBy(x => x).Select(g => $"{g.Key}={g.Count()}"));
            Console.WriteLine($"{option} {step} {generator} sources={generated.Length} changed={changed} {counts}");
            if (generated.Length != (i == 1 && option == "B" ? 4 : 3) ||
                changed != (i == 0 ? factoryChanges : updateChanges) || reasons.Length != 3)
                throw new InvalidOperationException("Unexpected output or incomplete tracking.");
        }
    }
    Check("initial", 3, option == "A" ? 3 : 4);
    input = input.ReplaceSyntaxTree(unrelated, Parse("class Other { public int X => 1; }"));
    Check("unrelated", 0, 0);
    var rule = Parse(model.Replace("[Range(0, 60)]", "[Range(0, 61)]"));
    input = input.ReplaceSyntaxTree(original, rule);
    Check("range", 1, 0);
    SyntaxTree Rename(SyntaxTree tree) => Parse(tree.ToString().Replace("ShipDate", "BookingDate"));
    input = input.ReplaceSyntaxTree(rule, Rename(rule)).ReplaceSyntaxTree(adapter, Rename(adapter));
    Check("rename", 1, 1);
}

var factory = new Factory().AsSourceGenerator();
var checks = new Updates().AsSourceGenerator();
var baseline = CSharpCompilation.Create("Plain", [imports, Parse(model)], references, options);
var plain = CSharpGeneratorDriver.Create(factory, checks).RunGenerators(baseline).GetRunResult();
if (plain.Results[1].GeneratedSources.Length != 0 || plain.Results[0].GeneratedSources.Length != 3)
    throw new InvalidOperationException("Unexpected opt-in.");
Console.WriteLine("Unselected A updates=0");
foreach (var (member, expected) in new[]
{
    ("private object Hidden { get; }", "INV001"),
    ("public int[] Values { get; }", "INV001"),
    ("public Version V { get; }", "INV001"),
    ("public static M Bypass() => new M(-1);", "INV003")
})
{
    var source = Parse($$"""
        using Immutive.Invariants;
        [assembly: System.Reflection.AssemblyMetadata("P4a.Update", "M")]
        [GenerateInvariantFactory]
        sealed partial class M
        {
            [System.ComponentModel.DataAnnotations.Range(1, 9)]
            public int Value { get; }
            {{member}}
        }
        """);
    var input = CSharpCompilation.Create("Unsupported", [imports, source], references, options);
    CSharpGeneratorDriver.Create(factory, checks).RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
    var issues = await output.WithAnalyzers([new Guard()]).GetAnalyzerDiagnosticsAsync();
    if (!diagnostics.Concat(issues).Any(d => d.Id == expected && d.Severity == DiagnosticSeverity.Error))
        throw new InvalidOperationException($"{expected} missing for {member}");
}
Console.WriteLine("A blocked hidden state, mutable array, unsupported Version and direct construction.");
