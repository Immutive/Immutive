using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Sequences
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<CSharpCompilation, CSharpParseOptions, CSharpCompilation> replace)
    {
        var additional = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var baseline = CSharpCompilation.Create("Queries", references: framework.Concat(additional),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int passed = 0;
        const string effect = "PURE001", partial = "PURE002", unknown = "PURE003";
        const string guarded = "[Pure] static bool Any(ImmutableArray<int> a, int min) => !a.IsDefault && ";
        const string reduce = "[Pure] static int Reduce(ImmutableArray<int> a) => a.IsDefault ? 0 : ";
        await Check("sum may overflow", reduce + "a.Sum();", partial, "a.Sum()");
        await Check("sum selector follows effect", reduce + "a.Sum(x => x * State.Rate);", effect, "State.Rate");
        await Check("double sum", "[Pure] static double Total(ImmutableArray<double> a) => a.IsDefault ? 0 : a.Sum();");
        await Check("mapped double sum", "[Pure] static double Total(ImmutableArray<int> a) => a.IsDefault ? 0 : a.Sum(x => (double)x);");
        await Check("min may be empty", reduce + "a.Min();", partial, "a.Min()");
        await Check("min after guard", reduce.Replace("IsDefault", "IsDefaultOrEmpty") + "a.Min();");
        await Check("max selector", reduce.Replace("IsDefault", "IsDefaultOrEmpty") + "a.Max(x => x * 2);");
        await Check("empty after filter", reduce.Replace("IsDefault", "IsDefaultOrEmpty") + "a.Where(x => x > 0).Max();", partial);
        await Check("custom comparison", reduce + "a.Min(Comparer<int>.Default);", unknown);
        await Check("string min is culture dependent", "[Pure] static string First(ImmutableArray<string> a) => a.IsDefault ? null : a.Min();", unknown);
        await Check("first", reduce + "a.FirstOrDefault();");
        await Check("guid capture", "[Pure] static bool Has(ImmutableArray<Guid> a, Guid id) => !a.IsDefault && a.Any(x => x == id);");
        await Check("date local", """
            [Pure] static int Upcoming(ImmutableArray<DateOnly> a) {
                var date = new DateOnly(2024, 2, 29);
                return a.IsDefault ? 0 : a.Count(x => x >= date);
            }
            """);
        await Check("first predicate", reduce + "a.FirstOrDefault(x => x > 10);");
        await Check("fallback", reduce + "Enumerable.FirstOrDefault(a, x => x > 0, -1);");
        await Check("fallback always evaluated", reduce + "Enumerable.FirstOrDefault(a, State.Rate);", effect, "State.Rate");
        await Check("fold", reduce + "a.Aggregate(0, (n, x) => n + x);");
        await Check("fold without seed", reduce + "a.Aggregate((n, x) => n + x);", partial);
        await Check("fold selector hidden state", reduce + "a.Aggregate(0, (n, x) => n + State.Rate);", effect, "State.Rate");
        await Check("fold seed hidden state", reduce + "a.Aggregate(State.Rate, (n, x) => n + x);", effect, "State.Rate");
        await Check("fold opaque", reduce + "a.Aggregate(0, Math.Max);", unknown);
        await Check("fold separation", reduce + "a.Select(x => x * 2).Aggregate(1, (n, x) => n + x);");
        await Check("uninitialized first", "[Pure] static int Head(ImmutableArray<int> a) => a.FirstOrDefault();", partial);
        await Check("intercepted sum", reduce + "Enumerable.Sum(a);", unknown, intercept: true);
        await Check("set chain", "[Pure] static bool Has(int x) => ImmutableHashSet<int>.Empty.Add(x).Contains(1);");
        await Check("set literal", "[Pure] static bool Has(int x) => ImmutableHashSet.Create(x).Contains(1);");
        await Check("dictionary chain", "[Pure] static bool Has(int x) => ImmutableDictionary.Create<int, string>().SetItem(x, \"a\").ContainsKey(1);");
        await Check("dictionary duplicate", "[Pure] static int Size(int x) => ImmutableDictionary<int,int>.Empty.Add(x, 0).Add(1, 1).Count;", partial);
        await Check("dictionary key may be null", "[Pure] static bool Has(string key) => ImmutableDictionary<string, int>.Empty.ContainsKey(key);", partial);
        await Check("dictionary key guarded", "[Pure] static bool Has(string key) => key != null && ImmutableDictionary<string, int>.Empty.ContainsKey(key);");
        await Check("dictionary clock", "[Pure] static bool Has(int key) => ImmutableDictionary<int, int>.Empty.SetItem(key, State.Rate).IsEmpty;", effect, "State.Rate");
        await Check("set retained local", "[Pure] static int Size(int key) { var values = ImmutableHashSet<int>.Empty.Add(key); return values.Add(3).Count; }");
        await Check("unknown comparer on input", "[Pure] static bool Has(ImmutableHashSet<int> s) => s.Contains(1);", unknown);
        await Check("explicit comparer", "[Pure] static bool Has(int key) => ImmutableHashSet.Create<int>(EqualityComparer<int>.Default).Contains(key);", unknown);
        await Check("dictionary unknown value equality", "[Pure] static bool Has(int key) => ImmutableDictionary<int, Bad>.Empty.SetItem(key, new Bad()).IsEmpty;",
            unknown, extra: "readonly struct Bad { public override int GetHashCode() => State.Rate; }");
        await Check("dictionary output", "[Pure] static ImmutableDictionary<int,int> Index(int key) => ImmutableDictionary<int,int>.Empty.SetItem(key, 3);");
        await Check("any", guarded + "a.Any(static x => x > 2);");
        await Check("predicate omitted", guarded + "a.Any();");
        const string accepts = " static bool Accept(int value, int threshold) => value > threshold;";
        await Check("argument capture", guarded + "a.Any(x => Accept(x, min));" + accepts);
        await Check("escaped argument capture", guarded + @"a.Any(x => Accept(x, m\u0069n));" + accepts);
        await Check("argument capture reread", guarded + "a.Any(x => Accept(x, min)) && min >= 0;" + accepts);
        await Check("captured value with later escaped write",
            guarded + @"a.Any(x => Accept(x, min)) && ++m\u0069n > 0;" + accepts, unknown, "min");
        await Check("captured value with later ref write",
            guarded + "a.Any(x => Accept(x, min)) && Change(ref @min);" + accepts +
            " static bool Change(ref int n) => ++n > 0;", unknown, "min");
        await Check("mutating capture by reference",
            guarded + "a.Any(x => Change(ref min)); static bool Change(ref int n) => ++n > 0;", unknown);
        await Check("out argument capture",
            guarded + "a.Any(x => Overwrite(out min)); static bool Overwrite(out int n) => (n = 3) > 0;", unknown);
        await Check("captured mutable static argument", guarded + "a.Any(x => Accept(State.Rate, min));" + accepts,
            effect, "State.Rate");
        await Check("capture in long expression", guarded + "a.Any(x => Accept(x, min) " +
            string.Concat(Enumerable.Repeat(" && true", 68)) + ");" + accepts);
        await Check("captured parameter implicit ref receiver",
            guarded + "a.Any(x => Accept(x, min)) && min.Change();" + accepts, unknown, "min",
            extra: "static class Extensions { public static bool Change(this ref int n) => ++n > 0; }");
        await Check("capture parameter", guarded + "a.All(x => x >= min);");
        await Check("filter and project", guarded + "a.Where(x => x > min).Select(x => x + 1).Any(x => x > 0);");
        await Check("terminal count", guarded + "a.Select(x => x * 2).Count() > min;");
        await Check("count predicate", guarded + "a.Count(x => x > min) > 1;");
        await Check("named predicate", guarded + "Enumerable.Any(predicate: x => x > min, source: a);");
        await Check("early return", """
            [Pure] static bool Any(ImmutableArray<int> a, int min)
            {
                if (a.IsDefaultOrEmpty) return false;
                return a.Any(x => { int twice = 2 * x; return twice > min; });
            }
            """);
        await Check("non-short-circuit", guarded.Replace("&&", "&") + "a.Any();", partial);
        await Check("long count", guarded + "a.Where(x => x > min).LongCount() > 0;");
        await Check("string projection", """
            [Pure] static bool Any(ImmutableArray<string> a) =>
                !a.IsDefault && a.Any(x => !string.IsNullOrEmpty(x) && x.Length < 10);
            """);
        await Check("string element may throw", """
            [Pure] static bool Any(ImmutableArray<string> a) => !a.IsDefault && a.Any(x => x.Length < 10);
            """, partial, "x.Length");
        await Check("enum and row", """
            [Pure] static bool Test(ImmutableArray<Line> a) => a.IsDefault || a.All(x => x.Amount > 0);
            """, extra: "readonly record struct Line(int Amount);");
        await Check("uninitialized", "[Pure] static bool Any(ImmutableArray<int> a) => a.Any(x => x > 0);", partial);
        await Check("wrong polarity", guarded.Replace("!a.", "a.") + "a.Any();", partial);
        await Check("unrelated guard", """
            [Pure] static bool Test(ImmutableArray<int> a, ImmutableArray<int> b) => !a.IsDefault && b.Any();
            """, partial);
        await Check("intercepted count", guarded + "Enumerable.Count(a) > 1;", unknown, "Enumerable.Count(a)", intercept: true);
        await Check("nested invocation", guarded + "a.Any(x => ((Func<int,int>)(y => y + 1))(x) > min);");
        await Check("nested effect", guarded + "a.Any(x => ((Func<int>)(() => State.Rate))() > x);", effect, "State.Rate");
        await Check("nested capture", guarded + "a.Any(x => ((Func<int>)(() => x))() > 0);", unknown);
        await Check("guarded divisor capture", """
            [Pure] static bool Any(ImmutableArray<int> a, int divisor) =>
                !a.IsDefault && divisor > 0 && a.Any(x => x / divisor > 1);
            """);
        await Check("lack of guard in alternative", """
            [Pure] static bool Any(ImmutableArray<int> a, int divisor) =>
                !a.IsDefault && (divisor > 0 || a.Any(x => x / divisor > 1));
            """, partial);
        await Check("predicate clock", guarded + "a.Any(x => x > Environment.TickCount);", effect, "Environment.TickCount");
        await Check("predicate state", guarded + "a.Where(x => x > State.Rate).Count() > 0;", effect, "State.Rate");
        await Check("selector division", guarded + "a.Select(x => x / min).Any(x => x > 0);", partial, "x / min");
        await Check("called helper", guarded + "a.Any(x => Test(x)); static bool Test(int n) => n < State.Rate;", effect, "State.Rate");
        await Check("mutable capture", """
            [Pure] static bool Test(ImmutableArray<int> a)
            {
                int limit = 1;
                return !a.IsDefault && a.Any(x => x > limit++);
            }
            """, unknown);
        await Check("captured input changed", guarded + "a.Any(x => x > ++min);", unknown);
        await Check("unknown callback factory", guarded + "a.Any(Filter()); static Func<int, bool> Filter() => x => x > 0;", unknown);
        await Check("unknown delegate", """
            [Pure] static bool Test(ImmutableArray<int> a, Func<int, bool> f) => !a.IsDefault && a.Any(f);
            """, unknown);
        await Check("mutable source", "[Pure] static bool Test(int[] a) => a.Any(x => x > 0);", unknown);
        await Check("unknown source", "[Pure] static bool Test(IEnumerable<int> a) => a.Any(x => x > 0);", unknown);
        await Check("unknown source in body", "[Pure] static bool Test() => Get().Any(x => x > 0); static IEnumerable<int> Get() => null;", unknown);
        await Check("unverified elements", "[Pure] static bool Test(ImmutableArray<int[]> a) => a.Any();", unknown);
        await Check("deferred result", "[Pure] static IEnumerable<int> Test(ImmutableArray<int> a) => a.Where(x => x > 0);", unknown);
        await Check("indexed overload", guarded + "Enumerable.Where(a, (x, i) => x > i).Any();", unknown);
        await Check("shadowed method", guarded + "Lookalike.Any(a, x => x > 0);", unknown,
            extra: "static class Lookalike { public static bool Any(ImmutableArray<int> a, Func<int, bool> test) => false; }");
        await Check("shadowed Enumerable", guarded + "Enumerable.Any(a);", effect, "Environment.TickCount",
            extra: """
                namespace System.Linq {
                    public static class Enumerable {
                        public static bool Any<T>(this ImmutableArray<T> values) => Environment.TickCount > 0;
                    }
                }
                """);
        await Check("shadowed collection", """
            [Pure] static bool Test(System.Collections.Immutable.ImmutableArray<int> a) => !a.IsDefault;
            """, unknown,
            extra: """
                namespace System.Collections.Immutable {
                    public struct ImmutableArray<T> { public bool IsDefault => false; }
                }
                """);
        await Check("unsupported operator", guarded + "a.First() == 1;", unknown);
        await Check("immediate lambda", "[Pure] static int Add(int n) => ((Func<int, int>)(x => x + n))(42);");
        await Check("immediate lambda effect", "[Pure] static int Read() => ((Func<int>)(() => State.Rate))();", effect, "State.Rate");
        await Check("immediate lambda input", "[Pure] static int Read() => ((Func<int,int>)(x => x))(State.Rate);", effect, "State.Rate");
        await Check("immediate lambda division", "[Pure] static int Div(int n) => ((Func<int>)(() => 1 / n))();", partial);
        await Check("order snapshot query", "", extra: """
            namespace Immutive.Immutability { internal sealed class ImmutableAttribute : Attribute {} }
            [Immutive.Immutability.Immutable, Pure] sealed record Order(ImmutableArray<int> Quantities)
            {
                public bool IsBulk(int minimum) => !Quantities.IsDefault && Quantities.Any(x => x > minimum);
            }
            """);
        await Check("readonly array field", "", extra: """
            readonly struct Stock
            {
                public readonly ImmutableArray<int> Levels;
                [Pure] public bool Has(int floor) => !Levels.IsDefault && Levels.Any(x => x > floor);
            }
            """);
        await Check("stored array", "", extra: """
            [Pure] readonly record struct Stock(ImmutableArray<int> Levels)
            {
                public bool Has(int floor) => !Levels.IsDefault && Levels.Any(x => x > floor);
            }
            """);
        await Check("stored array guard must match", "", partial, extra: """
            [Pure] readonly record struct Stock(ImmutableArray<int> Levels, ImmutableArray<int> Other)
            {
                public bool Has(int floor) => !Other.IsDefault && Levels.Any(x => x > floor);
            }
            """);
        await Check("read and return a verified array", "", extra: """
            [Pure] readonly record struct Stock(ImmutableArray<int> Levels)
            {
                public ImmutableArray<int> Other => Levels;
                public ImmutableArray<int> Read() { var values = Other; return values; }
            }
            """);
        await Check("custom getter is not storage", "", unknown, extra: """
            [Pure] readonly record struct Stock(ImmutableArray<int> Levels)
            {
                public ImmutableArray<int> Other => Levels;
                public bool Has(int floor) => !Other.IsDefault && Other.Any(x => x > floor);
            }
            """);
        const string map = "[Pure] static ImmutableArray<int> Map(ImmutableArray<int> values, int delta) => " +
            "values.IsDefault ? values : ";
        await Check("materialize guarded query", map + "values.Where(x => x > 0).Select(x => x + delta).ToImmutableArray();");
        await Check("direct array copy", map + "values.ToImmutableArray();");
        await Check("default array has a value but no storage",
            "[Pure] static ImmutableArray<int> Input() => default;");
        await Check("list default guard",
            "[Pure] static ImmutableList<int> Map(ImmutableList<int> a) => a is null ? [] : a.ToImmutableList();");
        await Check("reassigned capture", """
            [Pure] static ImmutableArray<int> Change(ImmutableArray<int> a)
            {
                var extra = 1;
                var b = a.Select(x => x + extra).ToImmutableArray();
                extra = 2;
                return b;
            }
            """, unknown);
        await Check("checked list materialization",
            "[Pure] static ImmutableArray<int> Copy(ImmutableList<int> a) => a is null ? [] : a.Reverse().ToImmutableArray();");
        await Check("list null guard must match source",
            "[Pure] static bool Test(ImmutableList<int> a, ImmutableList<int> b) => a != null && b.Any();", partial, "b");
        await Check("null guard from wrong object",
            "[Pure] static bool Test(Order a, Order b) => a.Rows is not null && b.Rows.Any();", partial, "b.Rows",
            "readonly record struct Order(ImmutableList<int> Rows);");
        await Check("direct array range", map + "ImmutableArray.CreateRange(values);");
        await Check("direct array range with projection", map + "ImmutableArray.CreateRange(values, x => x * delta);");
        await Check("list to array", """
            [Pure] static ImmutableArray<int> Map(ImmutableList<int> a) =>
                a is null ? ImmutableArray<int>.Empty : a.Select(x => x + 1).ToImmutableArray();
            """);
        await Check("array to list", """
            [Pure] static ImmutableList<int> Map(ImmutableArray<int> a) =>
                a.IsDefault ? ImmutableList<int>.Empty : a.Select(x => x * 2).ToImmutableList();
            """);
        await Check("list to list", """
            [Pure] static ImmutableList<int> Map(ImmutableList<int> a) =>
                a == null ? ImmutableList<int>.Empty : ImmutableList.CreateRange(a.Where(x => x >= 0));
            """);
        await Check("null list guard", """
            [Pure] static bool Any(ImmutableList<int> a) => a is not null && a.Any();
            """);
        await Check("null comparison reversed", """
            [Pure] static bool Any(ImmutableList<int> a) => null != a && a.Where(x => x > 0).Any();
            """);
        await Check("guaranteed initialized array", """
            [Pure] static int Read() => ImmutableArray.Create(1, 2, 3).Where(x => x > 0).ToImmutableArray().Count();
            """);
        await Check("guaranteed initialized list", """
            [Pure] static int Read() => ImmutableList.Create(1, 2, 3).Select(x => x + 1).ToImmutableList().Count;
            """);
        await Check("take skip reverse", map + "values.Skip(2).Take(delta).Reverse().ToImmutableArray();");
        await Check("query comprehension", map + "(from x in values where x > 0 select x + delta).ToImmutableArray();");
        await Check("effect in query comprehension", map + "(from x in values select x + State.Rate).ToImmutableArray();",
            effect, "State.Rate");
        await Check("with projection", """
            [Pure] static ImmutableArray<Line> Adjust(ImmutableArray<Line> source, int amount) =>
                source.IsDefaultOrEmpty ? ImmutableArray<Line>.Empty :
                source.Where(row => row.Price > 0).Select(row => row with { Price = row.Price + amount }).ToImmutableArray();
            """, extra: "readonly record struct Line(int Price);");
        await Check("new projection", """
            [Pure] static ImmutableList<Line> Adjust(ImmutableArray<int> a) =>
                a.IsDefault ? ImmutableList<Line>.Empty : a.Select(price => new Line(price)).ToImmutableList();
            """, extra: "readonly record struct Line(int Price);");
        await Check("named query arguments", map +
            "ImmutableArray.ToImmutableArray(Enumerable.Select(selector: x => x + delta, source: values));");
        await Check("capture stable local", """
            [Pure] static ImmutableArray<int> Map(ImmutableArray<int> a, int delta)
            {
                var factor = delta + 1;
                return a.IsDefault ? a : a.Select(x => x * factor).ToImmutableArray();
            }
            """);
        await Check("stable local source", """
            [Pure] static ImmutableList<int> Map(int n)
            {
                var a = ImmutableArray.Create(n, n + 1);
                return a.Select(x => x + 1).ToImmutableList();
            }
            """);
        await Check("local initialized after projection", """
            [Pure] static int Count(int n)
            {
                var a = ImmutableList.Create(n).Select(x => x * 2).ToImmutableArray();
                return a.Any() ? 1 : 0;
            }
            """);
        await Check("local reassignment invalidates initialization", """
            [Pure] static bool Test(int n)
            {
                var a = ImmutableArray.Create(n);
                a = default;
                return a.Any();
            }
            """, partial);
        await Check("read through stored member", """
            [Pure] static bool Any(Order a) => !a.Rows.IsDefault && a.Rows.Any();
            """, extra: "readonly record struct Order(ImmutableArray<int> Rows);");
        await Check("wrong receiver cannot establish guard", """
            [Pure] static bool Any(Order a, Order b) => !a.Rows.IsDefault && b.Rows.Any();
            """, partial, "b.Rows", "readonly record struct Order(ImmutableArray<int> Rows);");
        await Check("default receiver", """
            [Pure] static ImmutableArray<int> Map(ImmutableArray<int> values) => values.Select(x => x + 1).ToImmutableArray();
            """, partial, "values");
        await Check("nullable list", """
            [Pure] static ImmutableList<int> Map(ImmutableList<int> a) => a.Where(x => x > 0).ToImmutableList();
            """, partial, "a");
        await Check("risk in projection", map + "values.Select(x => 10 / x).ToImmutableArray();", partial, "10 / x");
        await Check("guarded division", map + "values.Select(x => x > 0 ? 10 / x : 0).ToImmutableArray();");
        await Check("projection hidden state", map + "values.Select(x => x + State.Rate).ToImmutableArray();", effect, "State.Rate");
        await Check("clock in filter", map + "values.Where(x => x < Environment.TickCount).ToImmutableArray();", effect, "Environment.TickCount");
        await Check("effect in skip argument", map + "values.Skip(State.Rate).ToImmutableArray();", effect, "State.Rate");
        await Check("impure lambda", map + "values.Select([Impure] (int x) => x).ToImmutableArray();", effect);
        const string synchronized = "[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] static (int x) => x";
        await Check("synchronized selector", map + $"values.Select({synchronized}).ToImmutableArray();", unknown, synchronized);
        await Check("synchronized immediate call", $"[Pure] static int Read() => ((Func<int,int>)({synchronized}))(1);", unknown, synchronized);
        await Check("impure helper", map + "values.Select(x => Load(x)).ToImmutableArray(); [Impure] static int Load(int x) => x;",
            effect, "Load(x)");
        await Check("impure source", """
            [Pure] static ImmutableArray<int> Map() => Read().ToImmutableArray();
            [Impure] static ImmutableArray<int> Read() => default;
            """, effect, "Read()");
        await Check("intercepted range", map + "ImmutableArray.CreateRange(values);", unknown, "ImmutableArray.CreateRange(values)", intercept: true);
        await Check("indexed select", map + "values.Select((x, i) => x + i).ToImmutableArray();", unknown);
        await Check("static method selector", map + "values.Select(F).ToImmutableArray(); static int F(int x) => x;");
        await Check("arbitrary source", "[Pure] static ImmutableArray<int> Map(IEnumerable<int> a) => a.ToImmutableArray();", unknown);
        await Check("arbitrary iterator", """
            [Pure] static ImmutableArray<int> Map() => Data().ToImmutableArray();
            static IEnumerable<int> Data() { yield return 10; }
            """, unknown);
        await Check("mutable source", "[Pure] static ImmutableList<int> Map(List<int> a) => a.ToImmutableList();", unknown);
        await Check("explicit cast", map + "((IEnumerable<int>)values).ToImmutableArray();", unknown);
        await Check("unsupported ordering comparer", map + "values.OrderBy(x => x).ToImmutableArray();", unknown);
        await Check("delegate factory", map + "values.Select(F()).ToImmutableArray(); static Func<int,int> F() => x => x;", unknown);
        await Check("escaping query", """
            [Pure] static IEnumerable<int> Map(ImmutableList<int> a) => a.Where(x => x > 0);
            """, unknown);
        await Check("mutable projected elements", """
            [Pure] static ImmutableArray<int[]> Map(ImmutableArray<int> a) => a.Select(x => new int[] { x }).ToImmutableArray();
            """, unknown);
        await Check("direct collection literal range", """
            [Pure] static ImmutableArray<int> Map(int n) => ImmutableArray.CreateRange<int>([n, n + 1]);
            """);
        await Check("deep pipeline", map + "values" + string.Concat(Enumerable.Repeat(".Skip(1)", 135)) +
            ".ToImmutableArray();", unknown);
        Console.WriteLine($"PASS Purity sequence contracts ({passed} cases)");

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
                """, options, "Query.cs");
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
