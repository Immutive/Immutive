using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class GenericCalls
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<CSharpCompilation, CSharpParseOptions, CSharpCompilation> replace)
    {
        const string unknown = "PURE003", effect = "PURE001", risk = "PURE002";
        const string identity = "static T Identity<T>(T value) => value; ";
        const string apply = "static R Apply<T, R>(T value, Func<T, R> transform) => transform(value); ";
        var baseline = CSharpCompilation.Create("Generic", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int passed = 0;

        await Check("opaque identity", "[Pure] " + identity);
        await Check("nested opaque values", identity + """
            [Pure] static T Twice<T>(T x) => Identity(Identity(x));
            [Pure] static int Call(int x) => Twice(x);
            """);
        await Check("select one", """
            [Pure] static T Choose<T>(bool first, T a, T b)
            {
                T item = first ? a : b;
                return item;
            }
            [Pure] static string Code(bool first) => Choose(first, "A", "B");
            """);
        await Check("generic defaults", "[Pure] static T Zero<T>() => default(T);");
        await Check("generic default literal", "[Pure] static T Zero<T>() => default;");
        await Check("generic struct", "[Pure] static T Keep<T>(T n) where T : struct => n;");
        await Check("generic effect", "[Pure] static T Observe<T>(T x) { var now = Environment.TickCount; return x; }",
            effect, "Environment.TickCount");
        await Check("generic recursion", "[Pure] static T Echo<T>(T x) => Echo(x);", unknown);
        await Check("intercepted identity", identity + "[Pure] static int Call() => Identity(1);",
            unknown, "Identity(1)", intercept: true);
        await Check("generic owner", "[Pure] static int Call() => Holder<int>.Id(1);", unknown,
            extra: "static class Holder<S> { public static T Id<T>(T x) => x; }");
        await Check("constrained virtual dispatch", """
            [Pure] static int Read<T>(T x) where T : IPrice => x.Read();
            """, unknown, extra: "interface IPrice { int Read(); }");
        await Check("constrained construction", "[Pure] static T Make<T>() where T : new() => new T();", unknown);
        await Check("no reference comparison", "[Pure] static bool Same<T>(T x, T y) where T : class => x == y;", unknown);
        await Check("unused mutable instantiation", """
            static int Constant<T>() => 0;
            [Pure] static int Read() => Constant<int>() + Constant<int[]>();
            """, unknown, "Constant<int[]>()");
        await Check("value type checked at each call", """
            static int Constant<T>() => 0;
            [Pure] static int Read() => Constant<int>() + Constant<Mutable>();
            """, unknown, "Constant<Mutable>()", extra: "struct Mutable { public int Value; }");
        await Check("user conversion entering helper", identity + """
            [Pure] static int Call(Line x) => Identity<int>(x);
            """, unknown, extra: """
            readonly record struct Line(int Value)
            {
                public static implicit operator int(Line x) => Environment.TickCount;
            }
            """);
        await Check("generic owner type parameter is not a method argument", """
            [Pure] static int Call() => Holder<int>.Read<int>(1);
            """, unknown, extra: "static class Holder<S> { public static T Read<T>(T x) => x; }");
        await Check("unknown type nested in generic call", """
            static int Constant<T>() => 0;
            [Pure] static int Run<T>() => Constant<T[]>();
            """, unknown, "Constant<T[]>()");
        await Check("generic partial implementation", """
            private static partial int Get<T>(T value);
            private static partial int Get<T>(T value) => 1;
            [Pure] static int Read() => Get(1);
            """, unknown);

        await Check("open Apply", "[Pure] " + apply);
        await Check("increment", apply + "[Pure] static int Run() => Apply(4, x => x + 1);");
        await Check("assembly defaults", apply + "static int Run() => Apply(4, x => x + 1);", byDefault: true);
        await Check("capture", apply + "[Pure] static int Run(int n) => Apply(4, x => x + n);");
        await Check("named arguments", apply + "[Pure] static int Run() => Apply(transform: x => x + 1, value: 4);");
        await Check("verified model", apply + "[Pure] static int Run(Line x) => Apply(x, line => line.Quantity);",
            extra: "readonly record struct Line(int Quantity);");
        await Check("factory", """
            static T Get<T>(Func<T> make) => make.Invoke();
            [Pure] static string Text() => Get(() => "A");
            """);
        await Check("two callback arguments", """
            static T Sum<T>(T x, T y, Func<T, T, T> f) => f(x, y);
            [Pure] static int Call() => Sum(1, 2, (a, b) => a + b);
            """);
        await Check("composed callbacks", """
            static C Map<A, B, C>(A x, Func<A, B> first, Func<B, C> second) => second(first(x));
            [Pure] static bool Call() => Map(1, x => x + 1, n => n > 0);
            """);
        await Check("second selector", apply + """
            [Pure] static int Run() => Apply(4, x => x + 1) + Apply(4, x => x + State.Rate);
            """, effect, "State.Rate");
        await Check("argument effect", apply + "[Pure] static int Run() => Apply(State.Rate, x => x);", effect, "State.Rate");
        await Check("helper effect", """
            static int Apply<T>(T value, Func<T, int> f) => f(value) + State.Rate;
            [Pure] static int Run() => Apply(3, x => x);
            """, effect, "State.Rate");
        await Check("unchecked helper in selector", apply + """
            static int Load() => State.Rate;
            [Pure] static int Run() => Apply(4, x => Load());
            """, effect, "State.Rate");
        await Check("clock in assembly", apply + "static int Run() => Apply(1, x => Environment.TickCount);",
            effect, "Environment.TickCount", byDefault: true);
        await Check("impure call", "[Impure] " + apply + "[Pure] static int Run() => Apply(1, x => x);",
            effect, "Apply(1, x => x)");
        await Check("impure selector", apply + "[Pure] static int Run() => Apply(1, [Impure] (int x) => x);", effect);
        await Check("selector risk", apply + "[Pure] static int Run() => Apply(1, x => 10 / x);", risk, "10 / x");
        await Check("implicit user conversion by selector", apply + """
            [Pure] static int Run(Line x) => Apply<Line, int>(x, item => item);
            """, unknown, extra: """
            readonly record struct Line(int Value)
            {
                public static implicit operator int(Line x) => Environment.TickCount;
            }
            """);
        await Check("forwarded callback stays in a verified helper", apply + """
            [Pure] static R Relay<T, R>(T x, Func<T, R> f) => Apply(x, f);
            """);
        await Check("callback optional", "[Pure] static T Read<T>(Func<T> f = null) => f();", unknown);
        await Check("mutated capture", apply + "[Pure] static int Run(int n) => Apply(1, x => n++);", unknown);
        await Check("static callback group", apply + "static int F(int n) => n; [Pure] static int Run() => Apply(1, F);");
        await Check("callback from factory", apply + """
            static Func<int, int> Get() => x => x;
            [Pure] static int Run() => Apply(1, Get());
            """, unknown);
        await Check("explicit null", apply + "[Pure] static int Run() => Apply<int,int>(1, null);", unknown);
        await Check("local delegate", "[Pure] static T Call<T>(T x, Func<T, T> f) { var h = f; return h(x); }", unknown);
        await Check("escaping callback", "[Pure] static Func<T,T> Later<T>(Func<T,T> f) => f;", unknown);
        await Check("reassigned delegate", "[Pure] static T Call<T>(T x, Func<T, T> f) { f = y => y; return f(x); }", unknown);
        await Check("ref delegate", "[Pure] static T Call<T>(T x, ref Func<T, T> f) => f(x);", unknown);
        await Check("shadowed Func", "delegate R Func<T,R>(T x); [Pure] " + apply, unknown);
        await Check("marker lookalike cannot skip a body", "[Other.Pure] static T Get<T>(T x) { var v = State.Rate; return x; }" +
            "[Pure] static int Call() => Get(1);", effect, "State.Rate",
            extra: "namespace Other { sealed class PureAttribute : System.Attribute { } }");

        Console.WriteLine($"PASS Purity generic contracts ({passed} cases)");

        async Task Check(string name, string source, string? expected = null, string? site = null,
            string extra = "", bool byDefault = false, bool intercept = false)
        {
            var options = new CSharpParseOptions();
            if (intercept) options = options.WithFeatures([new("InterceptorsNamespaces", "Replaced")]);
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using Immutive.Purity;
                {{(byDefault ? "[assembly: PureByDefault]" : "")}}
                static class State { public static int Rate; }
                static partial class Rules { {{source}} }
                {{extra}}
                """, options, "Generic.cs");
            var input = baseline.AddSyntaxTrees(tree);
            if (intercept) input = replace(input, options);
            CSharpGeneratorDriver.Create([new MarkerGenerator().AsSourceGenerator()], parseOptions: options)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            var severity = expected == risk ? DiagnosticSeverity.Info :
                byDefault ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected || diagnostics[0].Severity != severity ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
