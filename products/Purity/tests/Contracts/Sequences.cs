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
        await Check("any", guarded + "a.Any(static x => x > 2);");
        await Check("predicate omitted", guarded + "a.Any();");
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
        await Check("shadowed Enumerable", guarded + "Enumerable.Any(a);", unknown,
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
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{name}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
