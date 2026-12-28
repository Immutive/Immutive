using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["--write", var shape, var count, var path])
{
    File.WriteAllText(path, string.Join("\n", Shapes.Scalar(shape, int.Parse(count)).Files));
    return;
}

const int repeats = 5;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
        "System.Collections.dll" or "System.Linq.dll" or "System.Threading.Tasks.Parallel.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
    optimizationLevel: OptimizationLevel.Release, concurrentBuild: false);
var sum = Read("Pricing.cs");
string[] Sum(int rows) =>
[
    "global using System; global using System.Collections.Generic; global using System.Linq;",
    sum, Read("Shared.cs"), Read("MoneySum.cs"),
    $"internal static class Data {{ public static Order Make() => new(Shared<Line>.Create({rows}, i => new Line(1m, 1, i))); }}"
];
string? oneRowPlan = null;

if (args is ["--trace"]) { Trace(); return; }
Console.WriteLine($"Roslyn {typeof(CSharpCompilation).Assembly.GetName().Version}, Release, concurrentBuild=false, 1 warmup + {repeats} samples, ms.");
Console.WriteLine("shape n inputs methods calls ops chars utf8_B plain_emit gen emit gen+emit repeat_gen edit_gen edit_gen+emit changed_files");
foreach (var kind in new[] { "chain", "wide", "dense", "inputs" })
    foreach (var n in new[] { 8, 32, 62 }) Run(kind, n, Shapes.Scalar(kind, n));
foreach (var n in new[] { 1, 32, 512 }) Run("ops", n, Shapes.Scalar("ops", n));
foreach (var n in new[] { 1, 4, 16 }) Run("many", n, Shapes.Scalar("many", n));
foreach (var n in new[] { 1, 1_000_000 }) Run("sum", n, new Shapes(Sum(n), 1, 1, 0, 1));

var invalid = Create(Shapes.Scalar("chain", 63).Files);
var limit = CSharpGeneratorDriver.Create(new DeriveGenerator())
    .RunGeneratorsAndUpdateCompilation(invalid, out _, out var rejected);
if (rejected is not [{ Id: "DEP001", Severity: DiagnosticSeverity.Error }] ||
    limit.GetRunResult().GeneratedTrees.Length != 2) throw new Exception("Expected slot limit");
Console.WriteLine("1 input + 63 formulas: " + rejected[0].GetMessage());

// Separate from timings. Equal output strings do not prove Roslyn skipped generation.
void Trace()
{
    var files = Shapes.Scalar("many", 16).Files;
    var input = Create(files);
    var changed = input.ReplaceSyntaxTree(input.SyntaxTrees[1],
        CSharpSyntaxTree.ParseText(files[1].ReplaceFirst(" + 1;", " + 2;")));
    var driver = CSharpGeneratorDriver.Create([new DeriveGenerator().AsSourceGenerator()],
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
    var first = Generate(driver, input).Driver;
    foreach (var (label, request) in new[] { ("repeat", input), ("edit", changed) })
    {
        var next = Generate(first, request).Driver;
        var steps = next.GetRunResult().Results.Single().TrackedOutputSteps;
        foreach (var (name, runs) in steps)
        {
            var outcomes = runs.SelectMany(run => run.Outputs).GroupBy(x => x.Reason);
            Console.WriteLine($"{label} {name}: " + string.Join(", ", outcomes.Select(g => $"{g.Key}={g.Count()}")));
        }
        var actual = Sources(next);
        Console.WriteLine($"{label} changed text: {Sources(first).Count(kv => actual[kv.Key] != kv.Value)}");
    }
}

void Run(string kind, int n, Shapes shape)
{
    var files = shape.Files;
    var plain = files.Select(s => s.Replace("[Derive]", "")).ToArray();
    string edited = kind == "sum" ? files[1].Replace("x.Price *", "x.Price +")
        : files[1].ReplaceFirst(" + 1;", " + 2;");
    var samples = new List<Timing>();
    int bytes = 0, chars = 0, differences = 0;
    for (int i = -1; i < repeats; i++)
    {
        // Fresh syntax trees and compilations for each baseline; parsing the
        // user's C# and loading metadata are outside the timed intervals.
        double baseline = Emit(Create(plain));
        var input = Create(files);
        var changed = input.ReplaceSyntaxTree(input.SyntaxTrees[1], CSharpSyntaxTree.ParseText(edited));
        var first = Generate(CSharpGeneratorDriver.Create(new DeriveGenerator()), input);
        double emit = Emit(first.Output);
        var repeat = Generate(first.Driver, input);
        var next = Generate(repeat.Driver, changed);
        double again = Emit(next.Output);
        if (i >= 0) samples.Add(new(baseline, first.Ms, emit, repeat.Ms, next.Ms, again));
        if (i != 0) continue;

        var generated = Sources(first.Driver);
        var second = Sources(next.Driver);
        if (generated.Count != (kind == "many" ? n : 1) + 2) throw new Exception("Missing plan");
        chars = generated.Values.Sum(s => s.Length);
        bytes = generated.Values.Sum(s => Encoding.UTF8.GetByteCount(s));
        differences = generated.Count(kv => kv.Value != second[kv.Key]);
        if (differences != 1) throw new Exception("Expected exactly one changed plan");
        if (kind == "sum")
        {
            string plan = generated["Pricing.Sum.g.cs"];
            oneRowPlan ??= plan;
            if (plan != oneRowPlan) throw new Exception("Row count changed the plan");
            Console.WriteLine($"# sum {n}, plan alone {plan.Length} chars, {Encoding.UTF8.GetByteCount(plan)} bytes");
        }
    }
    double M(Func<Timing, double> f) => samples.Select(f).Order().ElementAt(repeats / 2);
    Console.WriteLine($"{kind} {n} {shape.Inputs} {shape.Functions} {shape.Calls} {shape.Operations} {chars} {bytes} " +
        $"{M(t => t.Plain):F2} {M(t => t.Gen):F2} {M(t => t.Emit):F2} {M(t => t.Gen + t.Emit):F2} " +
        $"{M(t => t.Repeat):F3} {M(t => t.Edit):F2} {M(t => t.Edit + t.Again):F2} {differences}");
}

CSharpCompilation Create(string[] files) =>
    CSharpCompilation.Create("Test", files.Select(s => CSharpSyntaxTree.ParseText(s)), references, options);

static (GeneratorDriver Driver, Compilation Output, double Ms) Generate(GeneratorDriver driver, Compilation input)
{
    var start = Stopwatch.GetTimestamp();
    driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    if (diagnostics.Length != 0) throw new Exception(string.Join("\n", diagnostics));
    return (driver, output, ms);
}

static double Emit(Compilation compilation)
{
    using var stream = new MemoryStream();
    var start = Stopwatch.GetTimestamp();
    var result = compilation.Emit(stream);
    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
    return ms;
}

static string Read(string name)
{
    using var reader = new StreamReader(typeof(Shapes).Assembly.GetManifestResourceStream(name)!);
    return reader.ReadToEnd();
}

static Dictionary<string, string> Sources(GeneratorDriver driver) =>
    driver.GetRunResult().Results.Single().GeneratedSources.ToDictionary(x => x.HintName, x => x.SourceText.ToString());

internal readonly record struct Timing(double Plain, double Gen, double Emit, double Repeat, double Edit, double Again);

internal static class Edit
{
    public static string ReplaceFirst(this string source, string original, string replacement)
    {
        int index = source.IndexOf(original, StringComparison.Ordinal);
        return source.Remove(index, original.Length).Insert(index, replacement);
    }
}
