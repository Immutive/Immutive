using System.Numerics;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class WordConditionChecks
{
    internal static void Run()
    {
        const string code = """
            static class C
            {
                static uint Now(ref uint a, ref uint b) { a = 0; return b & 3; }
                static uint Saved(ref uint a, ref uint b) { uint old = b; a = 0; return old & 1; }
                static uint Write(ref uint a, ref uint b, uint x) { a = x & 1; b = x & 2; return x & 4; }
                static uint Clear(ref uint a, ref uint b, uint x) { a = 0; b = 0; return 0; }
                static int Before(int x, ref int y) { y = 0; return checked(x + 1); }
                static int After(int x, ref int y) { int r = checked(x + 1); y = 0; return r; }
                static int Sum(int x, int y) => checked(x + y);
                static int Wrap(int x, int y) => unchecked(x + y);
                static uint Match(uint x, uint y) => (x & 15) + (y & 3) == 2 ? 1U : 0U;
                static uint Flat(uint x, uint y) => 0;
                static long Ends(long x) => x == long.MinValue ? 1L : x == long.MaxValue ? 2L : 0L;
                static long None(long x) => 0L;
                static ulong Sparse(ulong x) => x & 0x8000000000020001UL;
                static ulong Fork(ulong x) => (x & 6UL) == 2UL ? 0UL : x & 1UL;
                static ulong Zero(ulong x) => 0UL;
                static ulong Unsupported(ulong x) => 1UL / x;
            }
            """;
        var compilation = CSharpCompilation.Create("Conditions", [CSharpSyntaxTree.ParseText(code, path: "C.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var session = new AnalysisSession(compilation);
        WordSummary Get(string name) => session.AnalyzeWords("C." + name);
        WordCondition Rule(string left, string right, int i, Observe observe = Observe.All)
        {
            var a = Get(left);
            var b = Get(right);
            var rule = a.SubstitutionCondition(b, i, observe, new AnalysisOptions(2_000_000));
            if (!rule.Complete || rule.Parameter != i || rule.Observations != observe ||
                rule.Evidence.Subject != a || rule.Evidence.Other != b)
                throw new InvalidOperationException($"{left} vs {right} parameter {i} {observe} {rule.Reason}");
            return rule;
        }

        UInt128 n32 = UInt128.One << 32, n64 = UInt128.One << 64;
        // Distinct cells require bit 1 clear. One shared cell requires bit 0 clear.
        // Fixing a alone never suffices since a separate b can still be 2.
        Check<uint>(Rule("Now", "Saved", 1, Observe.Return), n32 >> 2, [0, 4, 0xfffffffc], [1, 2, 3, uint.MaxValue]);
        Check<uint>(Rule("Now", "Saved", 0, Observe.Return), 0, [], [0, 4, uint.MaxValue]);
        Check<uint>(Rule("Now", "Saved", 1, Observe.ExternalState), n32, [0, 1, 2, uint.MaxValue], []);
        Check<uint>(Rule("Now", "Saved", 1, Observe.Accesses), 0, [], [0, 4, uint.MaxValue]);

        // Independent differences in two stores and the returned value must all be excluded.
        Check<uint>(Rule("Write", "Clear", 2, Observe.Return), n32 >> 1, [1, 2, 8], [4, 7]);
        Check<uint>(Rule("Write", "Clear", 2, Observe.ExternalState), n32 >> 2, [0, 4], [1, 2]);
        Check<uint>(Rule("Write", "Clear", 2), n32 >> 3, [0, 8, 0xfffffff8], [1, 2, 4, 7]);

        // Both throw at MaxValue. The prior store is invisible in final state only if y was 0.
        Check<int>(Rule("Before", "After", 0, Observe.Return | Observe.Exception), n32, [int.MinValue, int.MaxValue], []);
        Check<int>(Rule("Before", "After", 0), n32 - 1, [int.MinValue, 0, int.MaxValue - 1], [int.MaxValue]);
        Check<int>(Rule("Before", "After", 1, Observe.ExternalState), 1, [0], [-1, 1, int.MaxValue]);
        Check<int>(Rule("Before", "After", 1, Observe.Accesses), 0, [], [0, 1]);
        // For each nonzero summand, some choice of the other summand overflows.
        Check<int>(Rule("Sum", "Wrap", 1, Observe.Exception), 1, [0], [int.MinValue, -1, 1, int.MaxValue]);
        Check<int>(Rule("Sum", "Wrap", 0, Observe.Return), 1, [0], [int.MinValue, -1, 1, int.MaxValue]);
        // Only low-bit pairs (0, 2), (1, 1), (2, 0) distinguish the two methods.
        Check<uint>(Rule("Match", "Flat", 0), 13 * (n32 >> 4), [3, 15, 19, uint.MaxValue], [0, 1, 2, 16, 18]);
        Check<uint>(Rule("Match", "Flat", 1), n32 >> 2, [3, 7, uint.MaxValue], [0, 1, 2, 4]);

        // Multiple return paths, sparse bit positions, and a full count beyond UInt64.
        Check<long>(Rule("Ends", "None", 0), n64 - 2, [long.MinValue + 1, 0, long.MaxValue - 1],
            [long.MinValue, long.MaxValue]);
        var sparse = Rule("Sparse", "Zero", 0);
        Check<ulong>(sparse, n64 >> 3, [0, 2, 1UL << 62], [1, 1UL << 17, 1UL << 63, ulong.MaxValue]);
        Check<ulong>(Rule("Sparse", "Zero", 0, Observe.Exception), n64, [0, ulong.MaxValue], []);
        // The low-bit test is shared by paths that skip different numbers of bits.
        Check<ulong>(Rule("Fork", "Zero", 0), 5 * (n64 >> 3), [0, 2, 3, 4, 6], [1, 5, 7]);
        Reject<ArgumentException>(() => sparse.Accepts(0L));

        var x = Get("Sparse");
        var y = Get("Zero");
        Unknown(x.SubstitutionCondition(Get("None"), 0));
        Unknown(Get("Unsupported").SubstitutionCondition(y, 0));
        Unknown(x.SubstitutionCondition(y, 0, options: new(1)));
        Unknown(x.SubstitutionCondition(y, 0, options: new(TimeLimit: TimeSpan.Zero)));
        Reject<ArgumentOutOfRangeException>(() => x.SubstitutionCondition(y, -1));
        Reject<ArgumentOutOfRangeException>(() => x.SubstitutionCondition(y, 1));
        Reject<ArgumentOutOfRangeException>(() => x.SubstitutionCondition(y, 0, 0));
        Reject<ArgumentOutOfRangeException>(() => x.SubstitutionCondition(y, 0, (Observe)16));
        Reject<OperationCanceledException>(() => x.SubstitutionCondition(y, 0, token: new(true)));
        Console.WriteLine("Passed projected conditions, alias, count and observation checks.");
    }

    private static void Check<T>(WordCondition condition, UInt128 count, T[] yes, T[] no)
        where T : unmanaged, IBinaryInteger<T>
    {
        if (condition.Count != count || !yes.All(condition.Accepts<T>) || no.Any(condition.Accepts<T>))
            throw new InvalidOperationException($"{condition.Evidence.Subject.Method} parameter {condition.Parameter} " +
                $"{condition.Observations} expected count {count}, got {condition.Count} or incorrect membership");
    }

    private static void Unknown(WordCondition condition)
    {
        if (condition.Complete || condition.Count != null || condition.Root != null ||
            !condition.Nodes.IsEmpty || string.IsNullOrWhiteSpace(condition.Reason))
            throw new InvalidOperationException("Expected an explanation and no condition");
        Reject<InvalidOperationException>(() => condition.Accepts(0UL));
    }

    private static void Reject<T>(Action call) where T : Exception
    {
        try { call(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }
}
