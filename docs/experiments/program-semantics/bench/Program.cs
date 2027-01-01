using System.Diagnostics;
using System.Globalization;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["heap"]) { HeapBench.Run(); return; }
if (args is ["heap-edits"]) { HeapEditBench.Run(); return; }
if (args is ["heap-sequence"])
{
    Console.WriteLine("phase\tms\tthread_alloc_B\tprocess_alloc_B\tmanaged_delta_B");
    foreach (int size in new[] { 16, 64, 256, 512 })
    {
        // Every call introduces another class. Rebuilding a map of all
        // known types at each step would make total allocation quadratic.
        var ids = Enumerable.Range(0, size);
        var source = Compile(string.Concat(ids.Select(i => $"class T{i} {{ }}")) +
            "sealed class Calls {" + string.Concat(ids.Select(i => $"T{i} F{i}() => null;")) +
            "void End(" + string.Join(",", ids.Select(i => $"T{i} arg{i}")) + ") {}" +
            "void Run() => End(" + string.Join(",", ids.Select(i => $"F{i}()")) + "); }");
        using var stream = new MemoryStream();
        var emit = source.Emit(stream);
        Validate(emit.Success, "compile calls");
        var session = new AnalysisSession(implementation: stream.ToArray());
        HeapCallSequence Query(int length) => session.BindCallSequence("Calls.Run(this Calls)", length);
        Validate(Query(size).Complete, "warm");
        foreach (int length in new[] { 1, size })
        {
            var sequence = Measure($"calls-{size}-{length}", () => Query(length));
            Validate(sequence.Complete && sequence.Calls.Length == length && sequence.Stack.Length == length + 1 &&
                sequence.Stack[0].Argument == 0 && sequence.Stack.Skip(1).Select(s => (s.Type, s.CallIndex))
                    .SequenceEqual(ids.Take(length).Select(i => ($"T{i}", (int?)i))), "call origins");
            Console.WriteLine($"# work={sequence.Work}");
        }
    }
    return;
}
int count = args.Length > 0 ? int.Parse(args[0]) : 1000;
int rounds = args.Length > 1 ? int.Parse(args[1]) : 4;
if (count < 1 || rounds < 1 || args.Length > 3) throw new ArgumentException("Expected positive method count and rounds");

var indices = Enumerable.Range(0, count);
string leaves = "public static class Leaves {\n" + string.Concat(indices.Select(i =>
    $"public static int L{i}(int x) => unchecked(x + {1000 + i});\n")) + "}";
const string step = """
    public static class Shared
    {
        public static int Step(ref int a, ref int b) { a = checked(a + 1); return b; }
    }
    """;
string callers = "public static class Calls {\n" + string.Concat(indices.Select(i =>
    $"public static int F{i}(int x) => Shared.Step(ref x, ref x);\n")) + "}";
string[] keys = [.. indices.Select(i => $"Leaves.L{i}"), "Shared.Step", .. indices.Select(i => $"Calls.F{i}")];

Console.WriteLine($"Runtime {Environment.Version} / Roslyn {typeof(CSharpCompilation).Assembly.GetName().Version}");
Console.WriteLine($"{count} independent + one Step + {count} callers, rounds={rounds}");
Console.WriteLine("phase\tms\tthread_alloc_B\tprocess_alloc_B\tmanaged_delta_B");
var initial = Measure("parse+create", () => Compile(leaves, step, callers));
if (args.Length == 3)
{
    // Each process measures one first-use environment. Include the cost of
    // optional preparation separately. Repeating a timeout may fail again.
    const string entry = "Calls.F0";
    if (args[2] is not ("interactive" or "diagnosed" or "prepared"))
        throw new ArgumentException("Expected interactive, diagnosed or prepared");
    var session = new AnalysisSession(initial, options: AnalysisOptions.Interactive);
    if (args[2] == "diagnosed")
        Validate(Measure("diagnostics", () => initial.GetDiagnostics()).Length == 0, "diagnostics");
    if (args[2] == "prepared")
        Validate(Measure("prepare", () => session.TryPrepareMethod(entry, out _)), "preparation");
    var results = new List<Summary>();
    for (int i = 1; i <= rounds; i++)
    {
        var result = Measure("query-" + i, () => session.Analyze(entry));
        Console.WriteLine($"# {i} {result.Reason ?? "complete"}");
        if (!result.Complete)
            Validate(result.Reason == "Time limit" && result.Exits.IsEmpty, "incomplete");
        results.Add(result);
    }
    // Simulate returning to a background worker after an interactive timeout.
    Validate(Measure("recover", () => session.TryPrepareMethod(entry, out _)), "recovery");
    var recovered = Measure("after-recovery", () => session.Analyze(entry));
    Console.WriteLine($"# recovered {recovered.Reason ?? "complete"}");
    results.Add(recovered);
    var offline = Measure("offline", () => new AnalysisSession(initial).Analyze(entry));
    Validate(offline.Complete && offline.Evaluate([41]).ReturnValue == 42, "offline");
    foreach (var result in results)
        Validate(result.Complete ? result.Compare(offline).Verdict == Verdict.Proved :
            result.Reason == "Time limit" && result.Exits.IsEmpty, "offline comparison");
    return;
}
var first = Measure("cold-first", () => Analyze(new AnalysisSession(initial), ["Calls.F0"]));
Validate(first.Session.Computed == 2 && first.Results[0].Evaluate([41]).ReturnValue == 42, "cold-first");
// New session over the same (now bound) Compilation, then the cached queries.
var baseline = Measure("full", () => Analyze(new AnalysisSession(initial), keys));
Validate(baseline.Session.Computed == keys.Length && baseline.Results.All(s => s.Complete), "baseline");
var warm = Measure("warm", () => Analyze(baseline.Session, keys));
Validate(warm.Results.SequenceEqual(baseline.Results), "cache hits");
var leavesOnly = keys[..count];
var callersOnly = keys[(count + 1)..];
Separate("leaves", leavesOnly, count);
Separate("callers", callersOnly, count + 1);

// The two alternatives each get a new, identical edit of the same initial
// compilation. Neither gets to use the other's edited Roslyn semantic caches.
for (int round = 1; round <= rounds; round++)
{
    Edit(round, false, leaves.IndexOf("1000);", StringComparison.Ordinal), "9999");
    Edit(round, true, step.IndexOf("1);", StringComparison.Ordinal), "2");
}
WorkLimits();

void Separate(string label, string[] names, int computed)
{
    var cohort = Measure(label, () => Analyze(new AnalysisSession(initial), names));
    Validate(cohort.Session.Computed == computed && cohort.Results.All(s => s.Complete), label);
}

void Edit(int round, bool shared, int position, string replacement)
{
    string label = (shared ? "shared" : "leaf") + "-" + round;
    Batch Run(bool update) => Measure(label + (update ? "-update" : "-fresh"), () =>
    {
        var tree = initial.SyntaxTrees[shared ? 1 : 0];
        var change = new TextChange(new TextSpan(position, replacement.Length), replacement);
        var edited = tree.WithChangedText(tree.GetText().WithChanges(change));
        var revision = initial.ReplaceSyntaxTree(tree, edited);
        return Analyze(update ? baseline.Session.Update(revision) : new AnalysisSession(revision), keys);
    });

    bool updateFirst = (round % 2 == 0) == shared;
    var a = Run(updateFirst);
    var b = Run(!updateFirst);
    var fresh = updateFirst ? b : a;
    var updated = updateFirst ? a : b;
    int changed = shared ? count + 1 : 1;
    Validate(fresh.Session.Computed == keys.Length && updated.Session.Computed == changed, label);
    for (int index = 0; index < keys.Length; index++)
    {
        var expected = fresh.Results[index];
        var actual = updated.Results[index];
        bool affected = shared ? index >= count : index == 0;
        Validate(ReferenceEquals(baseline.Results[index], actual) != affected &&
            expected.Compare(actual, Observe.All).Verdict == Verdict.Proved &&
            expected.Dependencies.ToHashSet().SetEquals(actual.Dependencies), keys[index]);
        int? value = index == count ? actual.Evaluate([0, 0], [0, 0]).ReturnValue : actual.Evaluate([0]).ReturnValue;
        int expectedValue = index >= count ? (shared ? 2 : 1) : affected ? 9999 : 1000 + index;
        Validate(value == expectedValue, keys[index]);
    }
    Console.WriteLine($"# {label} equivalent={keys.Length} reused={keys.Length - changed} recomputed={changed}");
}

static void WorkLimits()
{
    var args = Enumerable.Range(0, 9);
    var source = Compile($$"""
        public static class Cost
        {
            public static int Simple(int x) => checked(x + 1);
            public static int Loop(int x)
            {
                int i = 0;
                while (i < 256) { i = i + 1; }
                return x;
            }
            public static int Signs({{string.Join(", ", args.Select(i => $"int x{i}"))}})
            {
                int n = 0;
                {{string.Join("\n", args.Select(i => $"if (x{i} < 0) n = n + 1;"))}}
                return n;
            }
        }
        """);
    // Warm Roslyn binding and each path before comparing budgets in new sessions.
    // The middle profile isolates the work limit from the interactive deadline.
    var limited = AnalysisOptions.Interactive with { TimeLimit = null };
    foreach (var name in new[] { "Simple", "Loop", "Signs" })
    {
        string key = "Cost." + name;
        Validate(new AnalysisSession(source).Analyze(key).Complete, key);
        foreach (var options in new[] { AnalysisOptions.Interactive, limited, AnalysisOptions.Offline })
        {
            string label = $"{name}-{options.WorkLimit}" + (options.TimeLimit == null ? "" : "-interactive");
            var result = Measure(label, () => new AnalysisSession(source, options: options).Analyze(key));
            Console.WriteLine($"# {label} exits={result.Exits.Length} steps={result.MaximumSteps?.ToString() ?? "-"} reason={result.Reason ?? "-"}");
            if (options.TimeLimit != null && result.Reason == "Time limit")
                Validate(!result.Complete && result.Exits.IsEmpty, label);
            else if (options.WorkLimit == limited.WorkLimit && name != "Simple")
                Validate(!result.Complete && result.Reason == "Work limit" && result.Exits.IsEmpty, label);
            else if (name == "Simple") Validate(result.Complete && result.Throws == Frequency.May, label);
            else if (name == "Loop") Validate(result.Verify(Property.ReturnsInputPlus).Verdict == Verdict.Proved, label);
            else
            {
                Validate(result.Exits.Length == 512, label);
                for (int mask = 0; mask < 512; mask++)
                {
                    int[] input = args.Select(i => (mask & 1 << i) == 0 ? 0 : -1).ToArray();
                    Validate(result.Evaluate(input).ReturnValue == input.Count(x => x < 0), label);
                }
            }
        }
    }
}

static CSharpCompilation Compile(params string[] texts) => CSharpCompilation.Create("BenchSubject",
    texts.Select((text, i) => CSharpSyntaxTree.ParseText(text, path: $"Input{i}.cs")),
    [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
        concurrentBuild: false));

static Batch Analyze(AnalysisSession session, string[] names) =>
    new(session, Array.ConvertAll(names, name => session.Analyze(name)));

static void Validate(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException($"Validation failed for {label}");
}

// Force collections outside the timer. Delta is process-wide live managed
// memory with the input and result rooted. Caches and GC noise can move it
// either way. This does not measure peak memory or native allocations.
static T Measure<T>(string label, Func<T> run)
{
    long before = GC.GetTotalMemory(true);
    long total = GC.GetTotalAllocatedBytes(true);
    long thread = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    T result = run();
    double milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    long threadBytes = GC.GetAllocatedBytesForCurrentThread() - thread;
    long processBytes = GC.GetTotalAllocatedBytes(true) - total;
    long delta = GC.GetTotalMemory(true) - before;
    GC.KeepAlive(run);
    GC.KeepAlive(result);
    Console.WriteLine($"{label}\t{milliseconds:F3}\t{threadBytes}\t{processBytes}\t{delta}");
    return result;
}

internal sealed record Batch(AnalysisSession Session, Summary[] Results);
