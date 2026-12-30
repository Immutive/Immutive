using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Conditional
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<CSharpCompilation, CSharpParseOptions, CSharpCompilation> replace)
    {
        var additional = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var baseline = CSharpCompilation.Create("Pipelines", references: framework.Concat(additional),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int passed = 0;
        const string effect = "PURE001", partial = "PURE002", unknown = "PURE003";

        const string project = """
            static ImmutableArray<R> Project<T, R>(ImmutableArray<T> items, Func<T, bool> keep, Func<T, R> select) =>
                items.IsDefault ? ImmutableArray<R>.Empty : items.Where(keep).Select(select).ToImmutableArray();
            """;
        const string invoice = """
            [Pure] static ImmutableArray<int> Invoice(ImmutableArray<Line> items, int minimum) =>
                Project(items, line => line.Count > minimum, line => line.Count * line.Price);
            """;
        const string line = "readonly record struct Line(int Count, int Price);";
        await Check("filter and project", project + invoice, extra: line);

        await Check("annotated projection", "[Pure] " + project);
        await Check("uninitialized snapshot", project.Replace("items.IsDefault ? ImmutableArray<R>.Empty : ", "") + invoice,
            partial, "items", line);
        await Check("clock in filter", project + invoice.Replace("minimum,", "Environment.TickCount,"),
            effect, "Environment.TickCount", line);
        await Check("clock in projection", project + invoice.Replace("line.Price", "State.Rate"),
            effect, "State.Rate", line);
        await Check("selector throws", project + invoice.Replace("*", "/"), partial, "line.Count / line.Price", line);
        await Check("mutated capture", project + invoice.Replace("> minimum", "> minimum++"), unknown, extra: line);
        await Check("mutable element", project + """
            [Pure] static int Use() => Project<int[], int>(default, x => true, x => 1).Length;
            """, unknown);
        await Check("mutable result", project + """
            [Pure] static int Use() => Project<int, int[]>(default, x => true, x => default).Length;
            """, unknown);
        await Check("list projection", """
            [Pure] static ImmutableList<R> List<T, R>(ImmutableList<T> items, Func<T, R> f) =>
                items == null ? ImmutableList<R>.Empty : items.Select(f).ToImmutableList();
            """);
        await Check("list callback", """
            static bool Matches<T>(ImmutableList<T> items, Func<T, bool> accept) =>
                items != null && items.All(accept);
            [Pure] static bool Test(ImmutableList<int> items) => Matches(items, n => State.Rate == n);
            """, effect, "State.Rate");
        await Check("indexed predicate", """
            [Pure] static bool Matches<T>(ImmutableArray<T> items, Func<T, int, bool> match) =>
                !items.IsDefault && items.Where(match).Any();
            """, unknown);
        await Check("deferred result", """
            [Pure] static IEnumerable<T> Later<T>(ImmutableArray<T> items, Func<T, bool> keep) => items.Where(keep);
            """, unknown);
        await Check("input iterator", """
            [Pure] static ImmutableArray<R> Later<T,R>(IEnumerable<T> items, Func<T,R> f) =>
                items.Select(f).ToImmutableArray();
            """, unknown);
        await Check("custom comparison still unverified", """
            [Pure] static T Smallest<T>(ImmutableArray<T> items) => items.Min();
            """, unknown);
        await Check("first", """
            [Pure] static T First<T>(ImmutableArray<T> items, Func<T, bool> keep) =>
                items.IsDefault ? default : items.FirstOrDefault(keep);
            """);
        await Check("fold with seed", """
            [Pure] static R Fold<T, R>(ImmutableArray<T> items, R seed, Func<R, T, R> step) =>
                items.IsDefault ? seed : items.Aggregate(seed, step);
            """);
        await Check("empty fold", """
            [Pure] static T Fold<T>(ImmutableArray<T> items, Func<T, T, T> step) =>
                items.IsDefault ? default : items.Aggregate(step);
            """, partial);
        await Check("sum selector", """
            [Pure] static int Add<T>(ImmutableArray<T> items, Func<T, int> f) => items.IsDefault ? 0 : items.Sum(f);
            """, partial);
        await Check("projection with immediate lambda", """
            [Pure] static ImmutableArray<R> Run<T, R>(ImmutableArray<T> items, Func<T, R> f) =>
                items.IsDefault ? ImmutableArray<R>.Empty : items.Select(x => f(x)).ToImmutableArray();
            """);
        await Check("unmodified callback in lambda", """
            [Pure] static bool Run<T>(ImmutableArray<T> items, Func<T, bool> f) =>
                !items.IsDefault && items.Any(x => !f(x));
            """);
        await Check("overwriting callback in lambda", """
            [Pure] static bool Run<T>(ImmutableArray<T> items, Func<T, bool> f) =>
                !items.IsDefault && items.Any(x => { f = y => false; return f(x); });
            """, unknown);

        const string apply = "static R Apply<T,R>(T x, Func<T,R> f) => f(x); ";
        const string relay = "static R Relay<T,R>(T x, Func<T,R> f) => Apply(x, f); ";
        await Check("callback through two helpers", apply + relay + """
            [Pure] static int Read(int n) => Relay(n, x => x + 1);
            """);
        await Check("reversed named arguments", apply + relay.Replace("x, f)", "f: f, x: x)") + """
            [Pure] static int Read(int n) => Relay(f: x => x - 1, x: n);
            """);
        await Check("callback forwarded twice", apply + """
            static T Twice<T>(T x, Func<T,T> f) => Apply(Apply(x, f), f);
            [Pure] static int Read(int n) => Twice(n, x => x + 1);
            """);
        await Check("capture another callback during immediate evaluation", apply + """
            static R Chain<T,M,R>(T x, Func<T,M> a, Func<M,R> b) => Apply(x, y => b(a(y)));
            [Pure] static bool Test(int n) => Chain(n, x => x + 1, z => z == 2);
            """);
        await Check("rechecking same specialization", apply + relay + """
            [Pure] static int Read(int n) => Relay(n, x => x + 1) + Relay(n, x => State.Rate);
            """, effect, "State.Rate");
        await Check("rechecking different specializations", apply + relay + """
            [Pure] static int Read(int n) => Relay(n, x => x + 1) + Relay("n", x => Environment.TickCount);
            """, effect, "Environment.TickCount");
        await Check("mutable second specialization", apply + relay + """
            [Pure] static int Read() => Relay(3, x => x) + Relay<int[],int>(null, x => 0);
            """, unknown);
        await Check("helper body inspected too", apply.Replace("=> f(x);", "{ _ = State.Rate; return f(x); }") +
            "[Pure] " + relay, effect, "State.Rate");
        await Check("opaque value still cannot be inspected", apply + """
            [Pure] static string Render<T>(T x) => Apply(x, y => y.ToString());
            """, unknown);
        await Check("indirect callback assignment", apply + """
            [Pure] static T Relay<T>(T x, Func<T,T> f) { f = y => y; return Apply(x, f); }
            """, unknown);
        await Check("unverified delegate parameter", apply + relay + """
            [Pure] static int Read(int x, Func<int,int> f) => Relay(x, f);
            """, unknown);
        await Check("unverified delegate factory", apply + relay + """
            static Func<int,int> Get() => x => x;
            [Pure] static int Read(int n) => Relay(n, Get());
            """, unknown);
        await Check("explicit null", apply + relay + """
            [Pure] static int Read() => Relay<int,int>(1, null);
            """, unknown);
        await Check("optional callback forwarded", apply + "[Pure] " + relay.Replace("> f)", "> f = null)"), unknown);
        await Check("local alias", apply + """
            [Pure] static T Read<T>(T n, Func<T,T> f) { var g = f; return Apply(n, g); }
            """, unknown);
        await Check("callback stored", """
            static class Slot<T> { internal static Func<T,T> Last; }
            static T Cache<T>(T n, Func<T,T> f) { Slot<T>.Last = f; return f(n); }
            [Pure] static T Relay<T>(T n, Func<T,T> f) => Cache(n, f);
            """, effect);
        await Check("callback returned", """
            static Func<T,T> Later<T>(Func<T,T> f) => f;
            [Pure] static T Relay<T>(T n, Func<T,T> f) => Later(f)(n);
            """, unknown);
        await Check("callback recursion", "[Pure] " + relay.Replace("=> Apply", "=> Relay"), unknown);
        await Check("callback intercepted", "static T Keep<T>(T n, Func<T,T> f) => n; " +
            "[Pure] static int Read() => Keep(1, x => x);", unknown, "Keep(1, x => x)", intercept: true);

        const string group = "[Pure] static int Read(int x) => Relay(x, Cost); ";
        await Check("source method group", apply + relay + group + "static int Cost(int x) => x * 2;");
        await Check("method overload", apply + relay + group +
            "static int Cost(int x) => x; static int Cost(string x) => State.Rate;");
        await Check("static effect", apply + relay + group + "static int Cost(int x) => State.Rate;", effect, "State.Rate");
        await Check("impure method group", apply + relay + group + "[Impure] static int Cost(int x) => x;", effect);
        await Check("synchronized method group", apply + relay + group +
            "[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] static int Cost(int x) => x;",
            unknown);
        await Check("group arithmetic", apply + relay + group + "static int Cost(int x) => 1 / x;", partial, "1 / x");
        await Check("side effects during static initialization", apply + relay + group.Replace("Cost", "Table.Cost"), unknown,
            extra: "static class Table { static int Rate = Environment.TickCount; public static int Cost(int n) => n; }");
        await Check("group after safe group", apply + relay + """
            [Pure] static int Read(int x) => Relay(x, Cost) + Relay(x, Rate);
            static int Cost(int x) => x;
            static int Rate(int x) => Environment.TickCount;
            """, effect, "Environment.TickCount");
        await Check("group in a query", """
            [Pure] static int Total(ImmutableArray<int> xs) => xs.IsDefault ? 0 : xs.Select(Cost).Sum();
            static int Cost(int x) => Environment.TickCount;
            """, effect, "Environment.TickCount");
        await Check("group in a reducer", """
            [Pure] static int Total(ImmutableArray<int> xs) => xs.IsDefault ? 0 : xs.Aggregate(0, Merge);
            static int Merge(int sum, int x) => State.Rate;
            """, effect, "State.Rate");
        await Check("group instance", apply + relay + """
            [Pure] static int Read(int x, Item item) => Relay(x, item.Cost);
            """, unknown, extra: "readonly record struct Item(int Price) { public int Cost(int n) => n * Price; }");
        await Check("group with variance", apply + relay + """
            [Pure] static int Read(string text) => Relay<string,int>(text, Length);
            static int Length(object x) => 0;
            """, unknown);
        await Check("group from metadata", apply + relay + """
            [Pure] static int Read(int n) => Relay<int,int>(n, Math.Abs);
            """, unknown);
        await Check("generic target method", apply + relay + """
            [Pure] static int Read(int n) => Relay<int,int>(n, Cost<int>);
            static T Cost<T>(T n) => n;
            """, unknown);

        Console.WriteLine($"PASS Purity conditional calls ({passed} cases)");

        async Task Check(string name, string rule, string? expected = null, string? site = null, string extra = "", bool intercept = false)
        {
            var options = CSharpParseOptions.Default;
            if (intercept) options = options.WithFeatures([new("InterceptorsNamespaces", "Replaced")]);
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using System.Collections.Generic;
                using System.Collections.Immutable;
                using System.Linq;
                using Immutive.Purity;
                static class Rules { {{rule}} }
                static class State { public static int Rate; }
                {{extra}}
                """, options, "Conditional.cs");
            var input = baseline.AddSyntaxTrees(tree);
            if (intercept) input = replace(input, options);
            CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: options)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                diagnostics[0].Severity != (expected == partial ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning) ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
