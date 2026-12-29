using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Synthetic scaling probe. Each file contains one independent rule and one
// ordinary call site. Changing a threshold also changes that site's checksum.
internal static class Scale
{
    private readonly record struct Measurement(double Milliseconds, long Allocated);
    private sealed record Build(CSharpCompilation Raw, GeneratorDriver? Driver, byte[] Image,
        int MarkerBytes, int CallBytes, Measurement Sample);

    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.CSharp14)
            .WithFeatures(new Dictionary<string,string> { ["InterceptorsNamespaces"] = "AutoField" });
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release, deterministic: true, concurrentBuild: false);
        SyntaxTree Tree(string code, int i) => CSharpSyntaxTree.ParseText(code, parse, $"Price{i}.cs", Encoding.UTF8);
        string Rule(int i, bool edited) => $$"""
            public static class Price{{i}}
            {
                public static bool NeedsReview(int amount) => amount >= {{10000+i+(edited ? 1 : 0)}};
                public static bool Probe() => NeedsReview({{10000+i}});
            }
            """;

        Console.WriteLine("Scale: in-process Roslyn Release, serial compilation, UTF-8 without BOM, " +
            "median of 3, process-wide managed allocations. Fresh and reuse emit the same edited program.");
        Console.WriteLine("methods,mode,source_B,marker_B,calls_B,dll_B,fresh_ms,reuse_ms,fresh_alloc_B,reuse_alloc_B");
        foreach (int count in new[] {16, 128, 512})
        {
            int change = count / 2;
            var before = Enumerable.Range(0,count).Select(i => Rule(i,false)).Append(
                "public static class Check { public static bool[] Run() => new bool[] {" +
                string.Join(",", Enumerable.Range(0,count).Select(i => $"Price{i}.Probe()")) + "}; }").ToArray();
            var after = (string[])before.Clone();
            after[change] = Rule(change,true);
            foreach (bool enabled in new[] {false,true})
            {
                Build Compile(string[] files, Build? previous = null)
                {
                    long allocated = GC.GetTotalAllocatedBytes(precise:true);
                    long start = Stopwatch.GetTimestamp();
                    var raw = previous == null
                        ? CSharpCompilation.Create("PriceScale", files.Select(Tree), references, options)
                        : previous.Raw.ReplaceSyntaxTree(previous.Raw.SyntaxTrees.ElementAt(change), Tree(files[change],change));
                    Compilation target = raw;
                    GeneratorDriver? driver = null;
                    if (enabled)
                    {
                        driver = previous?.Driver ?? CSharpGeneratorDriver.Create(
                            [new MarkerGenerator().AsSourceGenerator(), new Optimize().AsSourceGenerator()], parseOptions:parse);
                        driver = driver.RunGeneratorsAndUpdateCompilation(raw, out target, out var errors);
                        if (!errors.IsEmpty) throw new InvalidOperationException(string.Join("\n",errors));
                    }
                    using var buffer = new MemoryStream();
                    var result = target.Emit(buffer);
                    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    allocated = GC.GetTotalAllocatedBytes(precise:true) - allocated;
                    if (!result.Success) throw new InvalidOperationException(string.Join("\n",result.Diagnostics.Take(8)));
                    int marker = 0, calls = 0;
                    if (driver != null)
                    {
                        foreach (var file in driver.GetRunResult().GeneratedTrees)
                        {
                            int length = Encoding.UTF8.GetByteCount(file.ToString());
                            if (file.FilePath.EndsWith("Calls.g.cs",StringComparison.Ordinal)) calls += length;
                            else if (file.FilePath.EndsWith("Immutive.PureAttribute.g.cs",StringComparison.Ordinal)) marker += length;
                            else throw new InvalidOperationException(file.FilePath);
                        }
                        if (marker == 0 || calls == 0) throw new InvalidOperationException("Missing generated source");
                    }
                    return new(raw, driver, buffer.ToArray(), marker, calls, new(ms, allocated));
                }

                var seed = Compile(before); // Unmeasured warmup and immutable pre-edit baseline.
                Verify(seed, count, -1);
                var fresh = new Measurement[3];
                var reuse = new Measurement[3];
                Build output = seed;
                for (int r = 0; r < 3; r++)
                {
                    // Start every edit from the original compiler state, never
                    // from an already edited compilation (which would be a no-op).
                    if (r%2 == 0) output = Compile(after);
                    var incremental = Compile(after,seed);
                    if (r%2 != 0) output = Compile(after);
                    fresh[r] = output.Sample;
                    reuse[r] = incremental.Sample;
                    if (!output.Image.AsSpan().SequenceEqual(incremental.Image))
                        throw new InvalidOperationException("Fresh and reused compilers emitted different programs");
                }
                Verify(output, count, change);
                double Time(Measurement[] runs) => runs.Select(r=>r.Milliseconds).Order().ElementAt(1);
                long Bytes(Measurement[] runs) => runs.Select(r=>r.Allocated).Order().ElementAt(1);
                string mode = enabled ? "optimized" : "plain";
                int source = after.Sum(s=>Encoding.UTF8.GetByteCount(s));
                Console.WriteLine(FormattableString.Invariant(
                    $"{count},{mode},{source},{output.MarkerBytes},{output.CallBytes},{output.Image.Length},{Time(fresh):F3},{Time(reuse):F3},{Bytes(fresh)},{Bytes(reuse)}"));
            }
        }
    }

    private static void Verify(Build build, int count, int edited)
    {
        var context = new AssemblyLoadContext(null, isCollectible:true);
        try
        {
            var asm = context.LoadFromStream(new MemoryStream(build.Image));
            var run = asm.GetType("Check")!.GetMethod("Run")!.CreateDelegate<Func<bool[]>>();
            var values = run();
            if (values.Length != count || values.Where((value,i) => value != (i != edited)).Any())
                throw new InvalidOperationException("Threshold mismatch after edit");
            // The generated code must actually be reached. Merely counting
            // attribute strings would not catch an unbound interceptor.
            if (build.Driver == null) return;
            var slots = asm.GetType("AutoField.Calls")!.GetFields(BindingFlags.Static|BindingFlags.NonPublic)
                .Where(f=>f.IsDefined(typeof(ThreadStaticAttribute),false)).ToArray();
            if (slots.Length != count || slots.Any(f=>f.GetValue(null) == null))
                throw new InvalidOperationException("Rule not intercepted");
        }
        finally { context.Unload(); }
    }
}
