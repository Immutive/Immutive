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
        await Check("repeated auto property followed by a same-named computed property", """
            readonly record struct Left(int N);
            readonly record struct Right(int Value) { public int N => State.Value; }
            static class Rules { [Pure] static int Call(Left a, Right b) => a.N + a.N + b.N; }
            """, (effect, "State.Value"));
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
        const string cart = "sealed class Cart { public int Count { get; set; } }";
        await Check("unused reference", cart + """
            static class Rules { [Pure] static int Price(Cart input, int value) => value; }
            """);
        await Check("null and non-null only", cart + """
            static class Rules
            {
                [Pure] static bool Missing(Cart x, object y) => x is null && y is not null;
                [Pure] static bool Present(int[] items) => items is not null;
                [Pure] static string Name(Cart x) => nameof(x.Count);
            }
            """);
        await Check("object framework guard", cart + """
            static class Rules
            {
                [Pure] static void Check(Cart x) => ArgumentNullException.ThrowIfNull(x);
                [Pure] static void CheckObject(object x) => ArgumentNullException.ThrowIfNull(x);
            }
            """, (risk, "ArgumentNullException.ThrowIfNull(x)"), (risk, "ArgumentNullException.ThrowIfNull(x)"));
        await Check("all uses must qualify", cart + """
            static class Rules { [Pure] static bool Missing(Cart x) => x is null || x.Count == 0; }
            """, (unknown, "Missing"));
        await Check("operator can execute user code", """
            sealed class Cart
            {
                public static bool operator ==(Cart a, Cart b) => ++State.Value == 0;
                public static bool operator !=(Cart a, Cart b) => !(a == b);
                [Pure] static bool Missing(Cart x) => x == null;
                [Pure] static bool Test(Cart x) => x is null;
            }
            """, (unknown, "Missing"));
        await Check("object forwarding", cart + """
            class Rules { static void Send(Cart x) {} [Pure] static void Forward(Cart x) => Send(x); }
            """, (unknown, "Forward"));
        await Check("type tests on sealed classes", """
            interface IMap<T> { }
            sealed class Left<T> : IMap<T> { }
            sealed class Right<T> : IMap<T> { }
            class Rules
            {
                [Pure] static bool IsLeft(IMap<int> m) => m is Left<int>;
                [Pure] static bool BuiltIn<T>(IMap<T> m) => m is Left<T> or Right<T>;
                [Pure] static bool Test(object value) => value is IMap<int>;
            }
            """, (unknown, "Test"));
        await Check("ignored actual expression still evaluated", cart + """
            static class Rules
            {
                static Cart Read() { State.Value++; return null; }
                static int Id(Cart input, int n) => n;
                [Pure] static int Test() => Id(Read(), 4);
            }
            """, (effect, "State.Value"));
        await Check("unused receiver", """
            sealed class View
            {
                int counter;
                [Pure] public string Echo(string label) => label;
                [Pure] public int Get() => counter;
                [Pure] public void Close() { }
            }
            """, (unknown, "Get"));
        await Check("unused receiver does not hide clock", """
            class View { [Pure] public int Read() => Environment.TickCount; }
            """, (effect, "Environment.TickCount"));
        await Check("type initializer still runs", """
            sealed class View { static View() { State.Value++; } [Pure] static int Read(object input) => 0; }
            """, (unknown, "Read"));
        await Check("no read of a mutable struct receiver", """
            struct Cursor { public int Position; [Pure] public void Dispose() {} }
            """);
        const string ids = """
            sealed record Id { public string Text { get; } }
            sealed record Entry { public Id Code { get; } }
            """;
        await Check("read stored scalar only", ids + """
            class Rules
            {
                [Pure] static string Text(Id id) => id is null ? "" : id.Text;
                [Pure] static string Label(Entry entry) => entry.Code.Text;
            }
            """, (risk, "entry.Code.Text"));
        await Check("storage access does not admit arbitrary getter", """
            sealed record Entry { public int Code => State.Value; }
            class Rules { [Pure] static int Label(Entry entry) => entry.Code; }
            """, (effect, "State.Value"));
        await Check("storage access does not infer immutable result", ids + """
            class Rules { [Pure] static Id Get(Entry entry) => entry.Code; }
            """, (unknown, "Get"));
        await Check("property with init stays opt-in", """
            sealed record Id(string Text);
            class Rules { [Pure] static string Label(Id id) => id.Text; }
            """, (unknown, "Label"));
        await Check("marked generic projection", """
            [Immutable] sealed record Box<T>(T Value);
            class Rules { [Pure] static int Read(Box<int> box) => box is null ? 0 : box.Value; }
            """);
        await Check("generic member is not a storage guarantee", """
            [Immutable] sealed record Box<T>(T Value) { public int Code => State.Value; }
            class Rules { [Pure] static int Read(Box<int> box) => box.Code; }
            """, (effect, "State.Value"));
        await Check("marked generic with mutable field", """
            [Immutable] sealed record Box<T>(T Value) { public int Version; }
            class Rules { [Pure] static int Read(Box<int> box) => box.Value; }
            """, (unknown, "Read"));
        await Check("mutable opts out of stored projections", """
            [Mutable] sealed record Row { public int Version { get; } }
            class Rules { [Pure] static int Read(Row row) => row.Version; }
            """, (unknown, "Read"));
        await Check("record projection rejects a synchronized getter", """
            sealed record Row { public int Version { [System.Runtime.CompilerServices.MethodImpl(
                System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] get; } }
            class Rules { [Pure] static int Read(Row row) => row.Version; }
            """, (unknown, "Read"));
        await Check("record projection respects the impure boundary", """
            sealed record Row { [Impure] public int Version { get; } }
            class Rules { [Pure] static int Read(Row row) => row.Version; }
            """, (effect, "row.Version"));
        await Check("no opt-in on closed generic", """
            sealed record Box<T>(T Value);
            class Rules { [Pure] static int Read(Box<int> box) => box.Value; }
            """, (unknown, "Read"));
        await Check("a generic substitution must itself be a value", """
            [Immutable] sealed record Box<T>(T Value, int Number);
            class Rules { [Pure] static int Read(Box<int[]> box) => box.Number; }
            """, (unknown, "Read"));
        await Check("immutable default on closed generic", """
            [assembly: Immutive.Immutability.ImmutableByDefault]
            [Pure] static class Rules { public static int Read(Box<int> box) => box is null ? 0 : box.Value; }
            sealed record Box<T>(T Value);
            """);
        await Check("argument guard still checks the name", cart + """
            static class Rules { [Pure] static void Check(Cart input) =>
                ArgumentNullException.ThrowIfNull(input, State.Value == 0 ? "yes" : "no"); }
            """, (effect, "State.Value"));
        await Check("no type pattern on interfaces", """
            interface ITax { }
            static class Rules { [Pure] static bool Tax(object x) => x is ITax or null; }
            """, (unknown, "Tax"));
        await Check("mutable input captured in a delegate", cart + """
            static class Rules { [Pure] static bool Read(Cart x) { Func<bool> f = () => x.Count > 0; return f(); } }
            """, (unknown, "Read"));
        await Check("opaque reference cannot mask a static write", cart + """
            static class Rules { [Pure] static bool Read(Cart x) { State.Value = 5; return x is null; } }
            """, (effect, "State.Value"));
        await Check("no static initialization through projection", """
            sealed record Id { static Id() { State.Value++; } public int Value { get; } }
            class Rules { [Pure] static int Read(Id id) => id.Value; }
            """, (unknown, "Read"));
        await Check("overlapping storage", """
            using System.Runtime.InteropServices;
            [StructLayout(LayoutKind.Explicit)]
            sealed record Row
            {
                [field: FieldOffset(0)] public int Value { get; }
                [FieldOffset(0)] public int Mutable;
            }
            static class Rules { [Pure] static int Read(Row row) => row is null ? 0 : row.Value; }
            """, (unknown, "Read"));
        await Check("unsupported use cannot hide independent effects", cart + """
            static class Rules { [Pure] static int Read(Cart x) { State.Value = 5; return x.Count; } }
            """, (effect, "State.Value"));
        await Check("projection budget", """
            sealed record Data {
                public int Code { get; }
            """ + string.Concat(Enumerable.Range(0, 4100).Select(i => $"public int F{i};")) + """
            }
            static class Rules { [Pure] static int Read(Data d) => d is null ? 0 : d.Code; }
            """, (unknown, "Read"));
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
                namespace Immutive.Immutability
                {
                    internal sealed class ImmutableAttribute : Attribute {}
                    internal sealed class MutableAttribute : Attribute {}
                    internal sealed class ImmutableByDefaultAttribute : Attribute {}
                }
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
