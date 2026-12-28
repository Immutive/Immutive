using System.Diagnostics;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

Op[] recipe = [new("Weigh"), new("Heat"), new("Knead", "Weigh"), new("Bake", "Heat", "Knead")];
const string example = """
    public static class Demo
    {
        public static string Run(bool early)
        {
            var start = Flow.Start();
            var ready = early ? start.Heat().Weigh() : start.Weigh().Heat();
            var dough = ready.Knead();
            var first = dough.Bake().Finish();
            var second = dough.Bake().Finish(); // Legal fork. These types do not enforce single ownership.
            return first == second ? first.Trim() : "mismatch";
        }
    }
    """;

var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
var settings = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
    optimizationLevel: OptimizationLevel.Release, concurrentBuild: false);
CSharpCompilation Compile(string name, string code, params MetadataReference[] dependencies) =>
    CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code)], [core, ..dependencies], settings);

static byte[] Image(CSharpCompilation c)
{
    using var stream = new MemoryStream();
    var result = c.Emit(stream);
    if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
    return stream.ToArray();
}

foreach (var layout in Enum.GetValues<Layout>())
{
    var source = Emit.Api(recipe, layout).Source;
    if (args.Contains("--show")) Console.WriteLine(CSharpSyntaxTree.ParseText(source).GetRoot().NormalizeWhitespace());
    var api = Image(Compile($"Flow{layout}", source));
    var reference = MetadataReference.CreateFromImage(api);
    var consumer = Image(Compile($"Demo{layout}", example, reference));
    var context = AssemblyLoadContext.Default;
    context.LoadFromStream(new MemoryStream(api));
    var run = context.LoadFromStream(new MemoryStream(consumer)).GetType("Demo")!
        .GetMethod("Run")!.CreateDelegate<Func<bool, string>>();
    if (run(true) != "Heat Weigh Knead Bake" || run(false) != "Weigh Heat Knead Bake")
        throw new Exception("Wrong trace");
    Console.WriteLine($"{layout}: {run(true)} / {run(false)}");

    Check(recipe, layout, reference, allOrders: true);
}

void Check(Op[] ops, Layout layout, MetadataReference reference, bool allOrders)
{
    // Independent oracle over words. Probe all orders of the small recipe,
    // then one representative per reachable state for the larger fork/join.
    var calls = new List<string>();
    var invalid = new HashSet<int>();
    var expected = new List<string[]>();
    var seen = new HashSet<string>();
    void Probe(string[] prefix, string chain)
    {
        if (!allOrders && !seen.Add(string.Join(",", prefix.Order()))) return;
        var legal = ops.Where(x => !prefix.Contains(x.Name) && x.After.All(prefix.Contains)).ToArray();
        string[] next = prefix.Length == ops.Length ? ["Finish"] : legal.Select(x => x.Name).ToArray();
        expected.Add(next);
        string v = $"p{expected.Count}";
        calls.Add($"var {v} = {chain};");
        foreach (string name in ops.Select(x => x.Name).Append("Finish"))
        {
            calls.Add($"{v}.{name}();");
            if (!next.Contains(name)) invalid.Add(calls.Count);
        }
        foreach (var op in legal) Probe([..prefix, op.Name], $"{chain}.{op.Name}()");
    }
    Probe([], "Flow.Start()");
    string test = "class Check { void Probe() {\n" + string.Join("\n", calls) + "\n} }";
    var check = Compile("Check", test, reference);
    var errors = check.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    string missing = layout == Layout.Explicit ? "CS1061" : "CS1929";
    if (errors.Any(e => e.Id != missing) || errors.Length != invalid.Count ||
        !invalid.SetEquals(errors.Select(e => e.Location.GetLineSpan().StartLinePosition.Line)))
        throw new Exception(string.Join("\n", errors.Select(d => d.ToString())));

    var tree = check.SyntaxTrees.Single();
    var model = check.GetSemanticModel(tree);
    var locals = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>();
    if (locals.Count() != expected.Count) throw new Exception("Incomplete receiver check");
    foreach (var (variable, want) in locals.Zip(expected))
    {
        var type = ((ILocalSymbol)model.GetDeclaredSymbol(variable)!).Type;
        var actual = model.LookupSymbols(variable.Span.End, type, includeReducedExtensionMethods: true)
            .OfType<IMethodSymbol>().Where(m => m.ContainingType.SpecialType != SpecialType.System_Object &&
                m.MethodKind is MethodKind.Ordinary or MethodKind.ReducedExtension)
            .Select(m => m.Name);
        if (!want.Order().SequenceEqual(actual.Order()))
            throw new Exception($"Receiver lookup: {type} wants {string.Join(",", want)}, got {string.Join(",", actual)}");
    }
    Console.WriteLine($"{layout}: {expected.Count} {(allOrders ? "prefix" : "state")} lookups; {expected.Sum(x => x.Length)} legal; {invalid.Count} rejected ({missing})");
}

if (args.Contains("--show")) return;

// Median of three SDK Roslyn parse + emit runs. The generator, metadata
// reference setup, JIT and runtime cost of closed generic types are excluded.
byte[] Measure(string shape, int n, Layout layout, int count, string code, params MetadataReference[] refs)
{
    var bytes = new long[3];
    var elapsed = new double[3];
    byte[] image = [];
    for (int k = 0; k < 3; k++)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        image = Image(Compile(refs.Length == 0 ? "Measure" : "Client", code, refs));
        elapsed[k] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        bytes[k] = GC.GetAllocatedBytesForCurrentThread() - before;
    }
    Console.WriteLine($"{shape,-9} {n,2} {layout,-9} {count,5} {code.Length,12} {image.Length,8} {elapsed.Order().ElementAt(1),11:F2} {bytes.Order().ElementAt(1),20}");
    return image;
}

Console.WriteLine("shape      n layout    steps source_chars pe_bytes   median_ms  median_thread_bytes");
foreach (var (shape, n) in new[] { ("chain", 10), ("forkJoin", 10), ("free", 8), ("free", 10), ("free", 20) })
{
    Op[] ops = shape == "forkJoin"
        ? [new("A0"), new("A1", "A0"), new("A2", "A1"), new("A3", "A0"), new("A4", "A3"),
           new("A5", "A0"), new("A6", "A5"), new("A7", "A0"), new("A8", "A7"), new("A9", "A2", "A4", "A6", "A8")]
        : Enumerable.Range(0, n).Select(i =>
            new Op($"A{i}", shape == "chain" && i > 0 ? [$"A{i-1}"] : [])).ToArray();
    foreach (var layout in Enum.GetValues<Layout>())
    {
        if (n > 10 && layout == Layout.Explicit) continue;
        var (code, count) = Emit.Api(ops, layout);
        if (layout == Layout.Chains && shape == "free")
        {
            if (code != Emit.Api(ops, Layout.Factored).Source) throw new Exception("No chains to fold");
            continue;
        }
        var api = Measure(shape, n, layout, count, code);
        if (shape != "forkJoin" && n != 8) continue;

        // Has the cost moved to the consumer? Reach one ordering vs every
        // reachable subset. Fixture labels are topological, so dropping the
        // highest set bit always gives a legal predecessor.
        var reference = MetadataReference.CreateFromImage(api);
        if (shape == "forkJoin") Check(ops, layout, reference, allOrders: false);
        bool Closed(int m) => ops.Where((_, i) => (m & (1 << i)) != 0)
            .All(op => op.After.All(s => (m & (1 << Array.FindIndex(ops, x => x.Name == s))) != 0));
        foreach (bool dense in new[] { false, true })
        {
            int last = (1 << n) - 1;
            var masks = Enumerable.Range(1, last).Where(Closed).Where(m => dense || (m & (m + 1)) == 0).ToArray();
            var body = masks.Select(m =>
            {
                int i = System.Numerics.BitOperations.Log2((uint)m);
                return $"var p{m} = p{m ^ (1 << i)}.A{i}();";
            });
            string use = "class Client { public static string Run() { var p0 = Flow.Start();\n"
                + string.Join("\n", body) + $"return p{last}.Finish(); }} }}";
            Measure(dense ? "allClient" : "oneClient", n, layout, masks.Length, use, reference);
        }
    }
}
