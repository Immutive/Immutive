using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.SemanticsAnalysis;

// Expected values come from Int32 bounds and the order of C# evaluations.
// The target is compiled for binding, never loaded or invoked here.
internal static class Independent
{
    private const string Source = """
        static class Probe
        {
            public static int Step(ref int a, ref int b) { a = checked(a + 1); return b; }
            public static int Saved(ref int a, ref int b) { int old = b; a = checked(a + 1); return old; }
            public static int Swapped(ref int a, ref int b) => Step(ref b, ref a);
            public static int Wrap(ref int a, ref int b) { a = unchecked(a + 1); return b; }
            public static int Twice(ref int a, ref int b)
            {
                int saved = Step(ref a, ref b);
                return Step(ref b, ref a);
            }
            static int First(int l, int r) => l;
            public static int Ordered(ref int a, ref int b)
                => First(Step(ref a, ref a), Step(ref b, ref b));
            public static int Copy(int a, ref int b) => Step(ref a, ref b);
            public static int Guard(ref int a)
                => a != 2147483647 && Step(ref a, ref a) > 0 ? 1 : 0;
            public static int Down(ref int a) { a = checked(a - 1); return a; }
            public static int Restore(ref int a) { int old = a; a = 5; a = old; return a; }
            public static int Commit(ref int a) { a = 5; return checked(a + 2147483647); }

            public static int Rebind(ref int a, ref int b) { a = ref b; a = 3; return b; }
            public static int Cleanup(ref int a) { try { return a; } finally { a = 0; } }
            public static int Reordered(ref int a, ref int b) => Step(b: ref a, a: ref b);
            public static int Invoke(int x) => ((System.Func<int, int>)(n => n + 1))(x);
            public static int Cycle(int x) => x == 0 ? 0 : Cycle(checked(x - 1));
            public static int Initializer(int x) => Stateful.Get(x);
        }
        static class Stateful
        {
            public static int Field;
            static Stateful() { Field = 1; }
            public static int Get(int x) => x;
        }
        """;

    public static void Run()
    {
        var compilation = CSharpCompilation.Create("Independent",
            [CSharpSyntaxTree.ParseText(Source, path: "Probe.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.AsEnumerable()));

        var session = new AnalysisSession(compilation);
        string[] supported = ["Step", "Saved", "Swapped", "Wrap", "Twice", "Ordered", "Copy",
                              "Guard", "Down", "Restore", "Commit"];
        var summaries = supported.ToDictionary(name => name, name => session.Analyze("Probe." + name));
        foreach (var (name, summary) in summaries)
            if (!summary.Complete)
                throw new InvalidOperationException($"{name} unexpected unknown: {summary.Reason}");

        void Check(string method, int[] input, int[]? cells, int? result, int[] after, int[] reads, int[] writes)
        {
            var actual = summaries[method].Evaluate(input, cells);
            if (actual.ReturnValue != result || actual.Overflow != (result is null)
                || !actual.After.SequenceEqual(after) || !actual.Reads.SequenceEqual(reads)
                || !actual.Writes.SequenceEqual(writes))
                throw new InvalidOperationException(
                    $"{method}({string.Join(',', input)}) cells=[{string.Join(',', cells ?? [])}] " +
                    $"expected result={result} after=[{string.Join(',', after)}] " +
                    $"reads=[{string.Join(',', reads)}] writes=[{string.Join(',', writes)}], " +
                    $"got result={actual.ReturnValue} overflow={actual.Overflow} after=[{string.Join(',', actual.After)}] " +
                    $"reads=[{string.Join(',', actual.Reads)}] writes=[{string.Join(',', actual.Writes)}]");
        }

        int[] edges = [int.MinValue, int.MinValue + 1, -2, -1, 0, 1, 5, 41, int.MaxValue - 2,
                       int.MaxValue - 1, int.MaxValue];
        foreach (int a in edges)
        {
            bool lower = a == int.MinValue, upper = a == int.MaxValue;
            int down = lower ? a : a - 1, up = upper ? a : a + 1;
            Check("Down", [a], null, lower ? null : down, [down], lower ? [0] : [0, 0], lower ? [] : [0]);
            Check("Guard", [a], null, !upper && up > 0 ? 1 : 0, [up], upper ? [0] : [0, 0, 0], upper ? [] : [0]);
            Check("Restore", [a], null, a, [a], [0, 0], [0, 0]);
            Check("Commit", [a], null, null, [5], [0], [0]);
            Pair(a, a, true);
            foreach (int b in edges)
            {
                Pair(a, b, false);
                Check("Copy", [a, b], null, upper ? null : b, [a, b], upper ? [] : [1], []);
            }
        }

        void Pair(int a, int b, bool alias)
        {
            int j = alias ? 0 : 1;
            int[] input = [a, b], cells = [0, j];
            bool failA = a == int.MaxValue, failB = b == int.MaxValue;
            int nextA = failA ? a : a + 1, nextB = failB ? b : b + 1;
            int[] afterA = [nextA, alias ? nextA : b], afterB = [alias ? nextB : a, nextB];
            Check("Step", input, cells, failA ? null : afterA[1], afterA,
                failA ? [0] : [0, j], failA ? [] : [0]);
            Check("Saved", input, cells, failA ? null : b, afterA, [j, 0], failA ? [] : [0]);
            Check("Swapped", input, cells, failB ? null : afterB[0], afterB,
                failB ? [j] : [j, 0], failB ? [] : [j]);
            int wrap = failA ? int.MinValue : nextA;
            Check("Wrap", input, cells, alias ? wrap : b, [wrap, alias ? wrap : b], [0, j], [0]);

            // The second increment sees the first store. A later throw preserves it.
            bool failed = failA || afterA[1] == int.MaxValue;
            int last = failed ? afterA[1] : afterA[1] + 1;
            int[] after = [alias ? last : nextA, last], writes = failA ? [] : failed ? [0] : [0, j];
            Check("Twice", input, cells, failed ? null : after[0], after,
                failA ? [0] : failed ? [0, j, j] : [0, j, j, 0], writes);
            // Left-to-right argument evaluation freezes the first value, even on alias.
            Check("Ordered", input, cells, failed ? null : nextA, after,
                failA ? [0] : failed ? [0, 0, j] : [0, 0, j, j], writes);
        }

        var step = summaries["Step"];
        Reject<ArgumentException>(() => step.Evaluate([1, 1]));
        Reject<ArgumentException>(() => step.Evaluate([1, 2], [0, 0]));
        Reject<ArgumentException>(() => step.Evaluate([1, 2], [0]));
        Reject<ArgumentException>(() => step.Evaluate([1], [0, 1]));
        foreach (var name in new[] { "Rebind", "Cleanup", "Reordered", "Invoke", "Cycle", "Initializer" })
        {
            var unknown = session.Analyze("Probe." + name);
            if (unknown.Complete || string.IsNullOrWhiteSpace(unknown.Reason))
                throw new InvalidOperationException($"{name} must explain why it is unsupported");
            bool pair = name is "Rebind" or "Reordered";
            Reject<InvalidOperationException>(() => unknown.Evaluate(pair ? [1, 2] : [1], pair ? [0, 1] : null));
        }
    }

    private static void Reject<T>(Action call) where T : Exception
    {
        try { call(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
