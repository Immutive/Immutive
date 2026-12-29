using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class Members
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        var passed = 0;
        await Check("readonly method", """
            struct Stock
            {
                public readonly int Count;
                [Pure] public readonly bool Fits(int n) => n <= Count;
            }
            """);
        await Check("struct helpers", """
            readonly struct Stock
            {
                public int Count { get; }
                private bool Fits(int n) => n <= Count;
                [Pure] public bool Available(int n) => n > 0 && Fits(n);
            }
            """);
        await Check("readonly record", """
            readonly record struct Line(int Price, int Count)
            {
                [Pure] public long Total() => (long)Price * Count;
            }
            class Order { [Pure] static long Cost(Line line) => line.Total(); }
            """);
        await Check("readonly clock", """
            struct Stock { [Pure] public readonly int Age(int start) => Environment.TickCount - start; }
            """, (effect, "Environment.TickCount"));
        await Check("readonly helper reads state", """
            readonly record struct Stock(int Count)
            {
                int Current() => Count + State.Value;
                [Pure] public int Read() => Current();
            }
            """, (effect, "State.Value"));
        await Check("mutable member", """
            struct Stock { public int Count; [Pure] public int Take() => --Count; }
            """, (unknown, "Take"));
        await Check("readonly mutable path", """
            readonly struct Stock { public readonly int[] Levels; [Pure] public int First() => Levels[0]; }
            """, (unknown, "First"));
        await Check("mutable auto property", """
            [Immutable] sealed class Stock { public int Count { get; set; } [Pure] int GetCount() => Count; }
            """, (unknown, "GetCount"));
        await Check("data marker does not opt in", """
            [Immutable] sealed record Stock(int Count) { public int Current() => State.Value; }
            """);
        await Check("sealed record input", """
            [Immutable] sealed record Stock(int Count) { public int Remaining(int n) => Count - n; }
            class Rules { [Pure] static int Check(Stock s, int n) => s is not null ? s.Remaining(n) : 0; }
            """);
        await Check("missing null check", """
            [Immutable] sealed record Stock(int Count);
            class Rules { [Pure] static int Check(Stock s) => s.Count; }
            """, (risk, "s.Count"));
        await Check("guarded field", """
            [Immutable] sealed class Stock { public readonly int Count; }
            class Rules { [Pure] static int Check(Stock s) { if (s is null) return -1; return s.Count; } }
            """);
        await Check("immutable helper effect", """
            [Immutable] sealed record Stock(int Count)
            {
                public int Available => Count - State.Value;
                [Pure] public bool Fits(int n) => n <= Available;
            }
            """, (effect, "State.Value"));
        await Check("auto property", """
            [Immutable, Pure] sealed class Stock
            {
                public int Count { get; init; }
                public int Remaining(int n) => Count - n;
            }
            """);
        await Check("mutable backing field in nested data", """
            [Immutable] sealed record Stock(Bin Bin) { [Pure] int Remaining() => Bin.Count; }
            [Immutable] sealed class Bin { public int Count; }
            """, (unknown, "Remaining"));
        await Check("immutable attribute alone cannot prove an arbitrary class", """
            [Immutable] class Stock { public virtual int Count => 1; [Pure] int Get() => Count; }
            """, (unknown, "Get"));
        await Check("derived class", """
            class Base { public int Count; }
            [Immutable] sealed class Stock : Base { [Pure] int Get() => Count; }
            """, (unknown, "Get"));
        await Check("recursive input", """
            [Immutable] sealed record Node(int Count, Node Next) { [Pure] int Get() => Count; }
            """, (unknown, "Get"));
        await Check("unrelated same short name", """
            [Other.Immutable] sealed record Stock(int Count) { [Pure] int Get() => Count; }
            namespace Other { class ImmutableAttribute : Attribute {} }
            """, (unknown, "Get"));
        await Check("type checks each explicit method once", """
            [Pure] static class Rules
            {
                static int Id(int n) => n;
                [Pure] public static int Current() => State.Value;
                static int Divide(int n, int d) => n / d;
                public class Other { public static int Read() => State.Value; }
            }
            """, (effect, "State.Value"), (risk, "n / d"));
        await Check("all partial declarations", """
            [Immutable, Pure] sealed partial record Line(int Price, int Count);
            sealed partial record Line
            {
                public long Total() => (long)Price * Count;
                int Current() => State.Value;
            }
            """, (effect, "State.Value"));
        await Check("readonly type", """
            [Pure] readonly record struct Stock(int Count)
            {
                public bool Available(int n) => n <= Count;
                public int Age(int start) => Environment.TickCount - start;
            }
            """, (effect, "Environment.TickCount"));
        await Check("lambda", """
            static class Rules { public static Func<int, int> F = [Pure] static (int x) => x + 1; }
            """);
        await Check("synchronized standalone lambda", """
            static class Rules { public static Func<int, int> F = [Pure, System.Runtime.CompilerServices.MethodImpl(
                System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] static (int x) => x; }
            """, (unknown, "=>"));
        await Check("lambda state", """
            static class Rules { public static Func<int, int> F = [Pure] (int x) => x + State.Value; }
            """, (effect, "State.Value"));
        await Check("lambda exception", """
            static class Rules { static Func<int, int> F = [Pure] (int x) => { return 100 / x; }; }
            """, (risk, "100 / x"));
        await Check("standalone closure", """
            class Rules { Func<int, int> Make(int m) => [Pure] (int x) => x + m; }
            """, (unknown, "m"));
        await Check("guarded standalone lambda", """
            class Rules
            {
                static Func<int, int, int, int> Limit = [Pure] static (int n, int lo, int hi) =>
                    lo <= hi ? Math.Clamp(n, lo, hi) : 0;
            }
            """);
        await Check("synchronized getter", """
            [Immutable] sealed class Stock
            {
                public int Count { [System.Runtime.CompilerServices.MethodImpl(
                    System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] get; }
                [Pure] public int Available() => Count;
            }
            """, (unknown, "Count"));
        Console.WriteLine($"PASS Purity member contracts ({passed} cases)");

        async Task Check(string name, string source, params (string Id, string Site)[] expected)
        {
            // The optional product's generated marker is internal to the consumer.
            // Package tests also run both real generators and analyzers together.
            var code = $$"""
                using System;
                using Immutive.Purity;
                using Immutive.Immutability;
                {{source}}
                static class State { public static int Value; }
                namespace Immutive.Immutability { internal sealed class ImmutableAttribute : Attribute {} }
                """;
            var input = CSharpCompilation.Create("Models", [CSharpSyntaxTree.ParseText(code, path: "Models.cs")],
                framework, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
            if (errors.Length != 0) throw new Exception($"{name}: compiler or generator error: {string.Join(", ", errors.AsEnumerable())}");
            var results = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            var actual = results.Select(d => (d.Id, d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan) ?? ""));
            if (!actual.OrderBy(x => x).SequenceEqual(expected.OrderBy(x => x)))
                throw new Exception($"{name}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", results)}]");
            if (name == "lambda state")
            {
                var document = output.GetSemanticModel(output.SyntaxTrees.First());
                var live = await output.WithAnalyzers(analyzers).GetAnalyzerSemanticDiagnosticsAsync(
                    document, null, CancellationToken.None);
                if (live.Length != 1 || live[0].Id != effect)
                    throw new Exception($"Missing lambda diagnostic in live analysis: {string.Join(", ", live)}");
            }
            passed++;
        }
    }
}
