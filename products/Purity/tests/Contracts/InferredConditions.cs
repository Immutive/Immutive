using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class InferredConditions
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<CSharpCompilation, CSharpParseOptions, CSharpCompilation> replace)
    {
        var baseline = CSharpCompilation.Create("ConditionalInput", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int passed = 0;
        const string effect = "PURE001", partial = "PURE002", unknown = "PURE003";
        const string route = """
            static T Route<T>(bool left, T value, Func<T,T> first, Func<T,T> second) =>
                left ? first(value) : second(value);
            """;
        const string choose = "Route(true, x, n => n + 1, n => Environment.TickCount)";
        const string run = "[Pure] static int Run(int x) => " + choose + ";";
        const string clock = "Environment.TickCount";

        await Check("first", route + run);
        await Check("other side", route + """
            [Pure] static int Run(int x) => Route(false, x, n => State.Rate, n => n);
            """);
        await Check("constant expression", route + run.Replace("true", "2 < 4"));
        await Check("named", route + """
            [Pure] static int Run(int x) => Route(second: n => State.Rate, first: n => n + 1, value: x, left: true);
            """);
        await Check("negated", route.Replace("left ?", "!left ?") + run.Replace("true", "false"));
        await Check("negated used", route.Replace("left ?", "!left ?") + run, effect, clock);
        await Check("runtime choice", route + run.Replace("true", "x == 0"), effect, clock);
        await Check("known choice still checks caller's argument", route + run.Replace("true, x", "true, State.Rate"),
            effect, "State.Rate");
        await Check("callee is still checked", route.Replace("first(value)", "State.Rate > 0 ? first(value) : value") + run,
            effect, "State.Rate");
        await Check("even dead callee paths are checked", route.Replace("second(value)", "State.Rate > 0 ? second(value) : value") +
            run.Replace(clock, "n"), effect, "State.Rate");
        await Check("choice changes", route + """
            [Pure] static int Run(int x) =>
                Route(true, x, n => n, n => State.Rate) + Route(false, x, n => n, n => Environment.TickCount);
            """, effect, clock);
        await Check("choice changes across types", route + """
            [Pure] static int Run(int x) =>
                Route(true, x, n => n, n => State.Rate) + Route(true, "abc", s => State.Text, s => s).Length;
            """, effect, "State.Text");
        await Check("must still check later callback", route + """
            [Pure] static int Run(int x) =>
                Route(false, x, n => State.Rate, n => n) + Route(false, x, n => n, n => Environment.TickCount);
            """, effect, clock);
        await Check("callback in both arms", route.Replace("first(value)", "second(value)") + run, effect, clock);
        await Check("guard itself uses callback", """
            static int RunIf<T>(T x, Func<T,bool> f) => f(x) ? 1 : 0;
            [Pure] static int Run(int x) => RunIf(x, y => Environment.TickCount > y);
            """, effect, clock);
        await Check("preceding use", """
            static T Route<T>(bool enabled, T x, Func<T,T> f) {
                T first = f(x);
                return enabled ? f(first) : first;
            }
            [Pure] static int Run(int x) => Route(false, x, y => Environment.TickCount);
            """, effect, clock);
        await Check("partial used", route + run.Replace("n + 1", "5 / n"), partial, "5 / n");
        await Check("partial skipped", route + run.Replace(clock, "5 / n"));
        await Check("active capture", route + run.Replace("n + 1", "x++").Replace(clock,"n"), unknown);
        await Check("captures with unused body", route + run.Replace(clock, "x++"));
        await Check("dynamic partial", route + run.Replace("true", "x > 0").Replace(clock, "5 / n"), partial);
        await Check("uninvoked generic callback", """
            static T Keep<T>(T x, Func<T,T> f) => x;
            [Pure] static int Run(int x) => Keep(x, n => State.Rate);
            """);
        await Check("intercepted", """
            static T Keep<T>(T x, Func<T,T> f) => x;
            [Pure] static int Run(int x) => Keep(x, n => n);
            """, unknown, intercept: true);
        await Check("choice in assembly", route + run, byDefault: true);
        await Check("dynamic choice in assembly", route + run.Replace("true", "x > 1"), effect, clock, byDefault: true);
        await Check("unchanged opaque guard", """
            static bool Valid<T>(bool enabled, T x, Func<T,bool> test) => enabled && test(x);
            [Pure] static bool Run(int x) => Valid(false, x, y => State.Rate > y);
            """);
        await Check("or", """
            static bool Valid<T>(bool skip, T x, Func<T,bool> test) => skip || test(x);
            [Pure] static bool Run(int x) => Valid(true, x, y => State.Rate > y);
            """);
        await Check("and right side evaluated", """
            static bool Valid<T>(bool enabled, T x, Func<T,bool> test) => enabled && test(x);
            [Pure] static bool Run(int x) => Valid(true, x, y => State.Rate > y);
            """, effect, "State.Rate");
        await Check("callback with fixed type", """
            static T Choose<T>(T x, T y, Func<bool> first) => first() ? x : y;
            [Pure] static int Run(int x) => Choose(x, 0, () => x > 0);
            """);
        await Check("callback with fixed type and effect", """
            static T Choose<T>(T x, T y, Func<bool> first) => first() ? x : y;
            [Pure] static int Run(int x) => Choose(x, 0, () => Environment.TickCount > 0);
            """, effect, clock);
        await Check("factory expression evaluated", route + """
            static Func<int,int> Get() => n => State.Rate;
            [Pure] static int Run(int x) => Route(true, x, n => n, Get());
            """, unknown);
        await Check("receiver expression evaluated", route + """
            [Pure] static int Run(int x) => Route(true, x, n => n, State.Current.Step);
            """, effect, "State.Current");
        await Check("inactive null", route + run.Replace("n => Environment.TickCount", "null"), unknown);
        await Check("inactive delegate argument read", route + run.Replace("n => Environment.TickCount", "State.Step"),
            effect, "State.Step");
        await Check("callback cannot be passed to an unknown target", route + """
            [Pure] static int Run(int x, Func<int,int> get) => Route(true, x, n => n, get);
            """, unknown);
        await Check("assigned flag", """
            static T RunIf<T>(bool use, T x, Func<T,T> f) { use = true; return use ? f(x) : x; }
            [Pure] static int Run(int x) => RunIf(false, x, y => Environment.TickCount);
            """, effect, clock);
        await Check("alias flag", """
            static T RunIf<T>(bool use, T x, Func<T,T> f) { ref bool alias = ref use; alias = true; return use ? f(x) : x; }
            [Pure] static int Run(int x) => RunIf(false, x, y => Environment.TickCount);
            """, effect, clock);
        await Check("argument escapes", """
            static class Slot<T> { internal static Func<T,T> Last; }
            static T RunIf<T>(bool use, T x, Func<T,T> f) { Slot<T>.Last = f; return use ? f(x) : x; }
            [Pure] static int Run(int x) => RunIf(false, x, y => y);
            """, effect);
        await Check("mutable type remains unsupported", route + """
            [Pure] static int Run(int x) => Route<int[]>(true, null, n => n, n => n) == null ? x : 0;
            """, unknown, "Route<int[]>(true, null, n => n, n => n)");

        const string guarded = """
            static T IfNeeded<T>(bool enabled, T x, Func<T,T> f)
            {
                if (!enabled) return x;
                return f(x);
            }
            """;
        const string skip = "[Pure] static int Run(int x) => IfNeeded(false, x, y => Environment.TickCount);";
        await Check("early return", guarded + skip);
        await Check("braced early return", guarded.Replace("return x;", "{ return x; }") + skip);
        await Check("early return active", guarded + skip.Replace("false","true"), effect, clock);
        await Check("early return dynamic", guarded + skip.Replace("false","x != 0"), effect, clock);
        await Check("partial early return", guarded.Replace("return x;", "{ if (enabled) return x; }") + skip,
            effect, clock);
        await Check("nested branch guard", route.Replace("second(value)", "value") + """
            [Pure] static int Run(int x) => Route(true, x, n => n, n => Environment.TickCount);
            """);
        const string relay = """
            static T Relay<T>(bool first, T x, Func<T,T> yes, Func<T,T> no) =>
                Route(second: no, left: first, first: yes, value: x);
            """;
        await Check("forwarded flag", route + relay + run.Replace("Route","Relay"));
        await Check("forwarded flag active", route + relay + run.Replace("Route","Relay").Replace("true","false"),
            effect, clock);
        await Check("forwarded flag dynamic", route + relay + run.Replace("Route","Relay").Replace("true","x != 0"),
            effect, clock);
        await Check("same inner argument forwarded twice", route + relay.Replace("first: yes","first: no") +
            run.Replace("Route","Relay"), effect, clock);
        await Check("forwarded fixed flag", route + relay.Replace("left: first", "left: true") +
            run.Replace("Route","Relay").Replace("true", "false"));
        await Check("changed flag in relay", route + relay.Replace("left: first", "left: !first") +
            run.Replace("Route","Relay"), effect, clock);
        await Check("same callback across distinct paths", route + """
            static T Mixed<T>(bool left, T x, Func<T,T> f) => Route(left, f(x), n => n, f);
            [Pure] static int Run(int x) => Mixed(true, x, n => Environment.TickCount);
            """, effect, clock);
        await Check("nested guards", """
            static T Both<T>(bool a, bool b, T x, Func<T,T> f) => a ? b ? f(x) : x : x;
            [Pure] static int Run(int x) => Both(x > 0, false, x, n => Environment.TickCount);
            """);
        await Check("check every use", """
            static T Both<T>(bool a, bool b, T x, Func<T,T> f) => a ? f(x) : b ? f(x) : x;
            [Pure] static int Run(int x) => Both(false, true, x, n => Environment.TickCount);
            """, effect, clock);
        string padding = string.Join(", ", Enumerable.Range(0, 30).Select(i => $"int v{i} = 0"));
        await Check("32 parameters", $$"""
            static T Skip<T>(T x, Func<T,T> f, {{padding}}) => x;
            [Pure] static int Run(int x) => Skip(x, n => Environment.TickCount);
            """);
        await Check("33 parameters revert to inspecting all callbacks", $$"""
            static T Skip<T>(T x, Func<T,T> f, {{padding}}, int v30 = 0) => x;
            [Pure] static int Run(int x) => Skip(x, n => Environment.TickCount);
            """, effect, clock);

        // Exercise the top bit and the first ordinal that would wrap to zero.
        foreach (int count in new[] { 30, 31 })
        {
            var slots = string.Join(", ", Enumerable.Range(0, count).Select(i => $"int v{i}"));
            var zeros = string.Join(", ", Enumerable.Repeat("0", count));
            await Check($"last callback at {count + 1}", $$"""
                static T Skip<T>(T x, {{slots}}, Func<T,T> f) => x;
                [Pure] static int Run(int x) => Skip(x, {{zeros}}, n => Environment.TickCount);
                """, count == 30 ? null : effect, count == 30 ? null : clock);
        }
        foreach (int count in new[] { 10, 240 })
        {
            var extra = string.Concat(Enumerable.Repeat("n = n + 1; ", count));
            await Check($"condition scan of {count} statements", $$"""
                static T Skip<T>(T x, Func<T,T> f) { int n = 0; {{extra}} return x; }
                [Pure] static int Run(int x) => Skip(x, n => Environment.TickCount);
                """, count == 10 ? null : effect, count == 10 ? null : clock);
        }

        Console.WriteLine($"PASS Purity inferred requirements ({passed} cases)");

        async Task Check(string name, string source, string? expected = null, string? site = null,
            bool intercept = false, bool byDefault = false)
        {
            var options = CSharpParseOptions.Default;
            if (intercept) options = options.WithFeatures([new("InterceptorsNamespaces", "Replaced")]);
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using Immutive.Purity;
                {{(byDefault ? "[assembly: PureByDefault]" : "")}}
                static class State { public static int Rate; public static string Text; public static Func<int,int> Step; public static Rule Current; }
                sealed class Rule { [Impure] public int Step(int x) => x + 1; }
                static class Rules { {{source}} }
                """, options, "Conditions.cs");
            var input = baseline.AddSyntaxTrees(tree);
            if (intercept) input = replace(input, options);
            CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: options)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            var severity = expected == partial ? DiagnosticSeverity.Info :
                byDefault ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected || diagnostics[0].Severity != severity ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
