using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

// This probe deliberately depends on the internal signatures of beta.5/beta.6.
// Keep reflection, context construction and JIT of the bridge outside the samples.
var library = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args.Single()));
Type Part(string name) => library.GetType("Immutive.Purity." + name, true)!;
var marker = (IIncrementalGenerator)Activator.CreateInstance(Part("MarkerGenerator"))!;
var start = Bridge();
using var process = Process.GetCurrentProcess();
var rows = new List<object>();
var cold = Probe();
var retained = GC.GetTotalMemory(true);
var warm = Probe();
var after = GC.GetTotalMemory(true);
Console.WriteLine(JsonSerializer.Serialize(new
{
    runtime = Environment.Version.ToString(), roslyn = typeof(CSharpCompilation).Assembly.GetName().Version!.ToString(),
    rows, retained_delta_bytes = after - retained, snapshots_alive = cold.Concat(warm).Count(reference => reference.IsAlive)
}));

[MethodImpl(MethodImplOptions.NoInlining)]
WeakReference[] Probe()
{
    bool first = rows.Count == 0;
    var begin = Begin();
    var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
        .Select(p => MetadataReference.CreateFromFile(p));
    var fields = string.Join("\n", Enumerable.Range(0, 8).Select(i => $"public int Value{i} {{ get; set; }}"));
    var tree = CSharpSyntaxTree.ParseText($$"""
        [assembly: Immutive.Purity.PureByDefault]
        class Order
        {
            {{fields}}
            public static int Total(int n) => Helper.Adjust(n);
        }
        """, path: "Order.cs");
    SyntaxTree Helper(bool clock) => CSharpSyntaxTree.ParseText(
        $"static class Helper {{ public static int Adjust(int n) => n + {(clock ? "System.Environment.TickCount" : "1")}; }}",
        path: "Helper.cs");
    var helper = Helper(false);
    var input = CSharpCompilation.Create("Order", [tree, helper], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false));
    End(begin, "compiler");

    begin = Begin();
    CSharpGeneratorDriver.Create(marker).RunGeneratorsAndUpdateCompilation(input, out var output, out var errors);
    End(begin, "generate");
    if (!errors.IsEmpty || output.SyntaxTrees.Count() != 3) throw new Exception("Unexpected generator result");
    var weak = new List<WeakReference>();
    foreach (var (edit, clock) in new[] { ("initial", false), ("clock", true), ("restore", false) })
    {
        begin = Begin();
        var current = edit == "initial" ? helper : Helper(clock);
        var compilation = edit == "initial" ? output : output.ReplaceSyntaxTree(helper, current);
        if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new Exception("Invalid fixture");
        var model = compilation.GetSemanticModel(tree);
        End(begin, edit + "_bind");
        weak.Add(new WeakReference(compilation));
        weak.Add(new WeakReference(model));

        var owner = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        var method = owner.Members.OfType<MethodDeclarationSyntax>().Single();
        var options = new AnalyzerOptions([]);
        Diagnostic? diagnostic = null;
        int count = 0;
        void Record(Diagnostic d) { count++; diagnostic = d; }
#pragma warning disable CS0618 // The real driver is measured separately in the package tests.
        SyntaxNodeAnalysisContext Context(SyntaxNode node) => new(node, model.GetDeclaredSymbol(owner)!, model,
            options, Record, static _ => true, CancellationToken.None);
#pragma warning restore CS0618
        var storage = owner.Members.OfType<PropertyDeclarationSyntax>().Cast<SyntaxNode>().Prepend(owner).Select(Context).ToArray();
        var entry = Context(method);

        begin = Begin();
        var analyze = start(compilation);
        End(begin, edit + "_policy");
        begin = Begin();
        foreach (var context in storage) analyze(context);
        End(begin, edit + "_selection");
        if (count != 0) throw new Exception("Unexpected storage diagnostic");

        begin = Begin();
        analyze(entry);
        End(begin, edit + "_first_root");
        Validate(1);
        if (!first && edit != "restore")
        {
            const int samples = 2048;
            begin = Begin();
            for (int i = 0; i < samples; i++) start(compilation);
            End(begin, edit + "_policy", samples);
            begin = Begin();
            for (int i = 0; i < samples; i++)
                foreach (var context in storage) analyze(context);
            End(begin, edit + "_selection", samples);
            if (count != 0) throw new Exception("Unexpected storage diagnostic");
            begin = Begin();
            for (int i = 0; i < samples; i++) analyze(entry);
            End(begin, edit + "_root", samples);
            Validate(samples);
        }

        void Validate(int samples)
        {
            if (clock ? count != samples || diagnostic is not { Id: "PURE001", Severity: DiagnosticSeverity.Error } ||
                diagnostic.Location.SourceTree != tree || tree.GetText().ToString(diagnostic.Location.SourceSpan) != "Helper.Adjust(n)" ||
                !diagnostic.AdditionalLocations.Any(site => site.SourceTree == current &&
                    current.GetText().ToString(site.SourceSpan) == "System.Environment.TickCount") : count != 0)
                throw new Exception($"Unexpected findings for {edit}: {count} {diagnostic}");
            count = 0;
            diagnostic = null;
        }
    }
    return weak.ToArray();

    void End((TimeSpan Cpu, long Bytes, long Stamp) from, string phase, int n = 1)
    {
        double ms = Stopwatch.GetElapsedTime(from.Stamp).TotalMilliseconds;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - from.Bytes;
        double cpu_ms = (process.TotalProcessorTime - from.Cpu).TotalMilliseconds;
        rows.Add(new { first, phase, n, ms, cpu_ms, bytes });
    }
}

(TimeSpan Cpu, long Bytes, long Stamp) Begin() =>
    (process.TotalProcessorTime, GC.GetAllocatedBytesForCurrentThread(), Stopwatch.GetTimestamp());

Func<Compilation, Action<SyntaxNodeAnalysisContext>> Bridge()
{
    var input = Expression.Parameter(typeof(Compilation));
    var assembly = Expression.Property(input, nameof(Compilation.Assembly));
    var lookup = Expression.Call(assembly, nameof(IAssemblySymbol.GetTypeByMetadataName), null,
        Expression.Constant("Immutive.Purity.PureAttribute"));
    var policy = Expression.Variable(Part("Contracts"));
    var assumptions = Expression.Variable(Part("Assumptions"));
    var context = Expression.Parameter(typeof(SyntaxNodeAnalysisContext));
    var analyze = Part("PurityAnalyzer").GetMethod("Analyze", BindingFlags.Static | BindingFlags.NonPublic)!;
    var body = Expression.Block([policy, assumptions],
        Expression.Assign(policy, Expression.New(policy.Type.GetConstructors().Single(), assembly, lookup)),
        Expression.Assign(assumptions, Expression.Call(assumptions.Type.GetMethod("Read")!,
            input, policy, Expression.Constant(CancellationToken.None))),
        Expression.Lambda<Action<SyntaxNodeAnalysisContext>>(Expression.Call(analyze, context, policy, assumptions), context));
    return Expression.Lambda<Func<Compilation, Action<SyntaxNodeAnalysisContext>>>(body, input).Compile();
}
