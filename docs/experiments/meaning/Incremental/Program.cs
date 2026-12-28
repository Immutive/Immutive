using System.Diagnostics;
using System.Globalization;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
        "System.Collections.dll" or "System.Linq.dll" or "System.Threading.Tasks.Parallel.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
    optimizationLevel: OptimizationLevel.Release, concurrentBuild: false);

CSharpCompilation Create(string[] files) => CSharpCompilation.Create("Experiment", files.Select((s, i) =>
    CSharpSyntaxTree.ParseText(s, path: $"Part{i}.cs")), references, options);
static CSharpCompilation Edit(CSharpCompilation before, int file, string text) =>
    before.ReplaceSyntaxTree(before.SyntaxTrees[file], CSharpSyntaxTree.ParseText(text, path: $"Part{file}.cs"));
static GeneratorDriver Driver(int mode, bool track = false)
{
    IIncrementalGenerator generator = mode == 0 ? new DeriveGenerator() : new ByValue(indexed: mode == 2);
    return CSharpGeneratorDriver.Create([generator.AsSourceGenerator()],
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, track));
}
static void Require(bool truth, string problem)
{
    if (!truth) throw new InvalidOperationException(problem);
}
static string[] Sources(GeneratorDriver driver) => driver.GetRunResult().Results.Single().GeneratedSources
    .OrderBy(x => x.HintName, StringComparer.Ordinal).Select(x => x.HintName + "\n" + x.SourceText).ToArray();
static string[] Errors(GeneratorDriver driver) => driver.GetRunResult().Diagnostics
    .Select(d => $"{d.Id} {d.Severity} {d.GetMessage()} {d.Location.GetLineSpan()}").Order().ToArray();

static void Compare(GeneratorDriver driver, GeneratorDriver other, string name)
{
    Require(Sources(driver).SequenceEqual(Sources(other)), $"Source mismatch at {name}");
    Require(Errors(driver).SequenceEqual(Errors(other)), $"Diagnostics mismatch at {name}");
}
static (int ran, int reused) Status(GeneratorDriver driver, string name)
{
    var result = driver.GetRunResult().Results.Single();
    var steps = name == "SourceOutput" ? result.TrackedOutputSteps : result.TrackedSteps;
    if (!steps.TryGetValue(name, out var set)) return (0, 0);
    var reasons = set.SelectMany(s => s.Outputs).Select(o => o.Reason).ToArray();
    int cached = reasons.Count(x => x == IncrementalStepRunReason.Cached);
    return (reasons.Length - cached, cached);
}

var files = Shapes.Scalar("many", 16).Files;
var initial = Create(files);
var changed = Edit(initial, 1, files[1].Replace(" + 1;", " + 2;"));
var comment = Edit(changed, 1, "// private comment\n" + changed.SyntaxTrees[1]);
var shared = Edit(comment, 0, files[0].Replace("int X0", "int Other, int X0"));
// The type of an unused property may change without changing the generated
// text. The consumer compilation must still bind it to the current type.
var retyped = Edit(shared, 0, files[0].Replace("int X0", "bool Other, int X0"));
var invalid = Edit(shared, 0, files[0].Replace("readonly ", ""));
var broken = Edit(comment, 1, files[1].Replace("s.X0 + 1", "System.Environment.TickCount"));
Console.WriteLine($"Roslyn {typeof(CSharpCompilation).Assembly.GetName().Version}. Stages are executed/reused counts.");
Console.WriteLine("case             old output   bind       render     output     DEP001");
GeneratorDriver old = Driver(0, true), next = Driver(2, true);
foreach (var (label, input, errors, expected) in new (string, CSharpCompilation, int, int)[]
{
    ("initial", initial, 0, 16), ("same", initial, 0, 0), ("one formula", changed, 0, 1),
    ("comment", comment, 0, 0), ("shared input", shared, 0, 16),
    ("retype Other", retyped, 0, 0), ("drop readonly", invalid, 16, 16), ("restore", shared, 0, 16),
    ("checked", shared.WithOptions(options.WithOverflowChecks(true)), 16, 16),
    ("undo checked", comment, 0, 16), ("clock", broken, 1, 1),
    ("move error", Edit(broken, 1, "\n\n" + broken.SyntaxTrees[1]), 1, 1),
    ("fix", initial, 0, 1)
})
{
    old = old.RunGenerators(input);
    next = next.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
    var render = Status(next, "Render");
    var source = Status(next, "SourceOutput");
    Console.WriteLine($"{label,-16} {Status(old, "SourceOutput"),-12} {Status(next, "Bind"),-10} {render,-10} {source,-10} {diagnostics.Length}");
    Compare(next, Driver(0).RunGenerators(input), label);
    Compare(next, Driver(2).RunGenerators(input), label);
    Require(diagnostics.Length == errors && diagnostics.All(d => d.Id == "DEP001" &&
        d.Location.SourceTree != null && input.ContainsSyntaxTree(d.Location.SourceTree)), label);
    Require(render == (expected, 16 - expected) && source == (expected, 16 - expected), label);
    if (label is "one formula" or "shared input" or "retype Other" or "fix")
    {
        string state = label switch
        {
            "shared input" => "new State(3, 8)",
            "retype Other" => "new State(true, 8)",
            _ => "new State(8)"
        };
        var test = CSharpSyntaxTree.ParseText($$"""
            internal static class Check
            {
                public static int Run()
                {
                    var s = {{state}};
                    var first = Calc0.Capture(s);
                    var second = first.Update(s with { X0 = 9 });
                    if (first.F7 != Calc0.F7(s) || second.F7 != Calc0.F7(s with { X0 = 9 }))
                        throw new System.Exception("ordinary call differs");
                    return second.F7;
                }
            }
            """);
        using var stream = new MemoryStream();
        var emitted = output.AddSyntaxTrees(test).Emit(stream);
        Require(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var context = new AssemblyLoadContext(label, isCollectible: true);
        try
        {
            stream.Position = 0;
            var run = context.LoadFromStream(stream).GetType("Check")!.GetMethod("Run")!.CreateDelegate<Func<int>>();
            Require(run() == (label == "fix" ? 45 : 46), label);
        }
        finally { context.Unload(); }
    }
}
Console.WriteLine("Sources and diagnostics agree with both fresh drivers for all revisions.");

static (GeneratorDriver driver, double ms, long bytes) Timed(GeneratorDriver driver, Compilation input)
{
    long before = GC.GetAllocatedBytesForCurrentThread();
    var start = Stopwatch.GetTimestamp();
    var updated = driver.RunGeneratorsAndUpdateCompilation(input, out _, out var diagnostics);
    double span = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Require(diagnostics.Length == 0, "Unexpected diagnostic in timing");
    return (updated, span, bytes);
}

if (args is ["--check"]) return;
Console.WriteLine("Median of 7 after one warmup. Mode: 0 original, 1 plan, 2 plan+index. Time ms, thread allocation B.");
Console.WriteLine("shape size mode cold_ms cold_B repeat_ms repeat_B edit_ms edit_B");
foreach (var (shape, n) in new[] { ("many", 16), ("dense", 62) })
{
    var parts = Shapes.Scalar(shape, n).Files;
    var times = new List<(int mode, double cold, long b0, double repeat, long b1, double edit, long b2)>();
    for (int round = 0; round <= 7; round++)
    {
        string[]? oracle = null;
        for (int i = 0; i < 3; i++)
        {
            int mode = (i + round) % 3;
            var input = Create(parts);
            var edit = Edit(input, 1, parts[1].Replace(" + 1;", " + 2;"));
            var a = Timed(Driver(mode), input);
            var b = Timed(a.driver, input);
            var c = Timed(b.driver, edit);
            Require((oracle ??= Sources(c.driver)).SequenceEqual(Sources(c.driver)), "Variant mismatch");
            if (round > 0) times.Add((mode, a.ms, a.bytes, b.ms, b.bytes, c.ms, c.bytes));
        }
    }
    foreach (var group in times.GroupBy(x => x.mode).OrderBy(g => g.Key))
    {
        static T Median<T>(IEnumerable<T> samples) => samples.Order().ElementAt(3);
        Console.WriteLine($"{shape} {n} {group.Key} {Median(group.Select(x => x.cold)):F2} {Median(group.Select(x => x.b0))} " +
            $"{Median(group.Select(x => x.repeat)):F2} {Median(group.Select(x => x.b1))} " +
            $"{Median(group.Select(x => x.edit)):F2} {Median(group.Select(x => x.b2))}");
    }
}
