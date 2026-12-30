using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class GenericExpansion
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string unknown = "PURE003", effect = "PURE001", risk = "PURE002";
        const string selector = """
            readonly record struct Rule(bool First)
            {
                public T Pick<T>(T a, T b) => First ? a : b;
                public R Map<T, R>(T x, Func<T, R> f) => f(x);
                public int Constant<T>() => 1;
            }
            """;
        const string first = "[Pure] static int Choose(Rule rule) => rule.Pick(1, 2);";
        const string change = """
            readonly struct Change<S> where S : notnull
            {
                public readonly S Next;
                private Change(S next) => Next = next;
                public static Change<S> Move(S next)
                {
                    ArgumentNullException.ThrowIfNull(next);
                    return new(next);
                }
                public static Change<S> Stop() => new(default!);
            }
            """;
        const string forward = "static Change<T> Echo<T>(T x) where T : notnull => Change<T>.Move(x); ";
        const string move = "[Pure] static Change<int> Move(int n) => Echo(n);";
        var baseline = CSharpCompilation.Create("Expansion", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        int passed = 0;

        await Check("generic instance method", first, selector);
        await Check("generic instance declaration", "", selector.Replace("public T Pick", "[Pure] public T Pick"));
        await Check("implicit receiver", "",
            selector.Replace("public T Pick", "[Pure] public int Get() => Pick(1, 2); public T Pick"));
        await Check("receiver is evaluated", "[Pure] static int Choose() => new Rule(Environment.TickCount > 0).Pick(1, 2);",
            selector, effect, "Environment.TickCount");
        await Check("receiver read each time", """
            [Pure] static int Choose(Rule rule) => rule.Pick(1, 2) + new Rule(State.Enabled).Pick(3, 4);
            """, selector, effect, "State.Enabled");
        await Check("argument is evaluated", first.Replace("1, 2", "1, Environment.TickCount"), selector,
            effect, "Environment.TickCount");
        await Check("body is evaluated", first, selector.Replace("=> First", "=> State.Enabled"), effect, "State.Enabled");
        await Check("boundary", first, selector.Replace("public T Pick", "[Impure] public T Pick"), effect);
        await Check("unverified type even when unused", "[Pure] static int Use(Rule r) => r.Constant<int>() + r.Constant<int[]>();",
            selector, unknown, "r.Constant<int[]>()");
        await Check("immediate callback", "[Pure] static int Use(Rule r) => r.Map(4, x => x + 1);", selector);
        await Check("callback read each time", """
            [Pure] static int Use(Rule r) => r.Map(4, x => x + 1) + r.Map(4, x => Environment.TickCount);
            """, selector, effect, "Environment.TickCount");
        await Check("mutable instance", first, selector.Replace("readonly record struct", "record struct"), unknown);
        await Check("virtual instance", first, "class Rule { public virtual T Pick<T>(T a, T b) => a; }", unknown);
        await Check("interface call", first, "interface Rule { T Pick<T>(T a, T b); }", unknown);
        await Check("recursive generic instance", first, selector.Replace("First ? a : b", "Pick(a, b)"), unknown);
        await Check("closed factory", forward + move, change);
        await Check("guard on reference", forward + "[Pure] static Change<string> Move(string s) => Echo(s);", change,
            risk, "ArgumentNullException.ThrowIfNull(next)");
        await Check("closed generic helper cache separates bindings", forward + """
            [Pure] static Change<string> Move(string s) { var a = Echo(1); return Echo(s); }
            """, change, risk, "ArgumentNullException.ThrowIfNull(next)");
        await Check("closed factory body state", forward + move,
            change.Replace("return new(next);", "var t = Environment.TickCount; return new(next);"), effect, "Environment.TickCount");
        await Check("closed factory argument state", forward + move.Replace("Echo(n)", "Echo(Environment.TickCount)"),
            change, effect, "Environment.TickCount");
        await Check("closed factory constructor state", forward + move,
            change.Replace("=> Next = next;", "{ Next = next; var t = Environment.TickCount; }"), effect, "Environment.TickCount");
        await Check("closed factory hidden storage", forward + move, change.Replace("public readonly S", "readonly int[] a; public readonly S"), unknown);
        await Check("two type arguments", """
            static Pair<B,A> Swap<A,B>(A a, B b) => new(b, a);
            [Pure] static Pair<string,int> Use(int n, string s) => Swap(n, s);
            """, "readonly record struct Pair<X,Y>(X Left, Y Right);");
        await Check("method type substitution is not a conversion", forward + move.Replace("Echo(n)", "Echo<int>(new Count(n))"),
            change + "readonly record struct Count(int N) { public static implicit operator int(Count c) => Environment.TickCount; }", unknown);
        await Check("mutating callback", """
            static Change<T> Pass<T>(T value, Func<T,T> f) where T : notnull => Change<T>.Move(f(value));
            [Pure] static Change<int> Use() => Pass(1, x => Environment.TickCount);
            """, change, effect, "Environment.TickCount");

        await Check("closed callback", """
            static Change<T> Pass<T>(T value, Func<T,T> f) where T : notnull => Change<T>.Move(f(value));
            [Pure] static Change<int> Use() => Pass(1, x => x+1);
            """, change);
        var open = change.Replace("public static Change<S> Move", "[Pure] public static Change<S> Move");
        await Check("opaque factory declaration", "", open, risk, "ArgumentNullException.ThrowIfNull(next)");
        await Check("opaque default", "", change.Replace("public static Change<S> Stop", "[Pure] public static Change<S> Stop"));
        await Check("hidden state on open factory", "", open.Replace("return new(next);",
            "var t = Environment.TickCount; return new(next);"), effect, "Environment.TickCount");
        await Check("opaque constructor state", "", open.Replace("=> Next = next;",
            "{ Next = next; var t = Environment.TickCount; }"), effect, "Environment.TickCount");
        await Check("hidden array in storage", "", open.Replace("public readonly S", "readonly int[] a; public readonly S"), unknown);
        await Check("no open type tests", "", open.Replace("return new(next);", "if (next is int) return default; return new(next);"), unknown);
        await Check("no open virtual dispatch", "", open.Replace("return new(next);",
            "var n = next.GetHashCode(); return new(next);"), unknown);
        await Check("constructor constraint", "", open.Replace("notnull", "new()").Replace("new(next)", "new(new S())"), unknown);
        await Check("constrained static dispatch", "",
            "interface IBuild<T> { static abstract T Build(); }" + open.Replace("notnull", "IBuild<S>").Replace("new(next)", "new(S.Build())"), unknown);
        await Check("unrelated storage parameter", "", """
            readonly record struct Tag<S>(S Item)
            {
                [Pure] public static Tag<T> Wrap<T>(T value) => new(value);
            }
            """, unknown);
        await Check("mutable binding at checked use", "[Pure] static int Read() { Change<int[]>.Stop(); return 1; }",
            change, unknown);
        await Check("opaque wrapper cannot be forwarded to an array", "", open.Replace("return new(next);",
            "var boxed = new[] {next}; return new(next);"), unknown);
        await Check("nested storage", "", change + """
            readonly record struct Plan<S,E>(Change<S> State, E Effect) where S : notnull
            {
                [Pure] public static Plan<S,E> Execute(S next, E entry) => new(Change<S>.Move(next), entry);
            }
            """, risk, "ArgumentNullException.ThrowIfNull(next)");
        await Check("nullable receiver", first,
            "namespace Immutive.Immutability { internal sealed class ImmutableAttribute : Attribute {} }" +
            "[Immutive.Immutability.Immutable] sealed class Rule { public T Pick<T>(T a, T b) => a; }", risk, "rule.Pick(1, 2)");

        Console.WriteLine($"PASS Purity generic expansion ({passed} cases)");

        async Task Check(string name, string members, string types, string? expected = null, string? site = null)
        {
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using Immutive.Purity;
                static class State { public static bool Enabled; }
                static class Rules { {{members}} }
                {{types}}
                """, path: "Expansion.cs");
            CSharpGeneratorDriver.Create(new MarkerGenerator().AsSourceGenerator())
                .RunGeneratorsAndUpdateCompilation(baseline.AddSyntaxTrees(tree), out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{name}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
