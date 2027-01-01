using System.Numerics;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.TerminationKind;

internal static class TerminationChecks
{
    private const ulong All = 1UL << 32;
    private const int Step = 1 << 30;
    private const string Source = """
        static class D {
            static int Signed(int x) { int count = 0; while (0 != (x >>= 1)) { count++; } return count; }
            static int Logical(int x) { int count = 0; while (0 != (x >>>= 1)) { count++; } return count; }
            static int Spin(int x) { while (true) { } }
            static int Flip(int x) { while (x != 0) x = checked(-x); return x; }
            static int Fault(int x) { while (x != int.MinValue) x = int.MinValue; return checked(-x); }
            static int Quarter(int x) { while (x != 0) x = unchecked(x + 1073741824); return x; }
            static int Checked(int x) { while (x != 0) x = checked(x + 1073741824); return x; }
            static int Late(int x) {
                while (x != 0) {
                    if (x == 1) return checked(x + int.MaxValue);
                    x >>= 1;
                }
                return x;
            }
            static int Nested(int x) {
                while (x != 0) {
                    while ((x & 1) == 0) x >>>= 1;
                    x >>= 1;
                }
                return x;
            }
            static int Two(int x) {
                while (x < -1) x >>= 1;
                while (x > 1) x >>= 1;
                return checked(int.MaxValue + x);
            }
            static int Flag(int x) { int y = x; while (x != 0) { x = y; y = 0; } return x; }
            static int Counter(int x) {
                int y = int.MaxValue - 2;
                while (x != 0) {
                    x >>>= 1;
                    checked { ++y; }
                }
                return y;
            }
            static int Guard(int x) { while (x == 0 && checked(-x) == 0) x = 1; return x; }
            static int Slow(int x) { while (x != 0) x = unchecked(x + 1); return x; }
            static int Stack(int x) => x + 17;
            static int Call(int x) => Signed(x);
            static int Ref(ref int x) => 0;
            static int Args(int x, int y) => x;
            static int NoArgs() => 0;
            static uint Wrong(uint x) => x;
            static int state;
            static int Field(int x) => x + state;
        }
        """;

    internal static void Run()
    {
        var compilation = CSharpCompilation.Create("Termination", [CSharpSyntaxTree.ParseText(Source, path: "D.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Check("source", compilation);
        foreach (var mode in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var emitted = compilation.WithOptions(compilation.Options.WithOptimizationLevel(mode)).Emit(stream);
            if (!emitted.Success) throw new InvalidOperationException(string.Join("\n", emitted.Diagnostics));
            var image = stream.ToArray();
            Check(mode.ToString(), image: image);

            // The back edge carries x without consuming it, so even dropping
            // the live stack would not cause a later underflow. Metadata only.
            // ldarg.0; loop: br.s loop; ldarg.0; ret
            byte[] body = [2, 0x1F, 17, 0x58, 0x2A];
            int start = image.AsSpan().IndexOf(body);
            if (start < 0 || start != image.AsSpan().LastIndexOf(body))
                throw new InvalidOperationException("Unexpected Roslyn encoding for Stack");
            image[start + 1] = 0x2B;
            image[start + 2] = 0xFE;
            image[start + 3] = 0x02;
            var modified = new AnalysisSession(implementation: image);
            Unknown(modified.AnalyzeTermination("D.Stack"), "nonempty back edge");
        }
        Console.WriteLine("Passed normal, overflowing and divergent loops across source and IL.");
    }

    private static void Check(string origin, CSharpCompilation? source = null, byte[]? image = null)
    {
        var session = new AnalysisSession(source, image);
        var samples = Enumerable.Range(-32, 65).Concat(
            from k in Enumerable.Range(0, 32)
            from sign in new[] { -1, 1 }
            from offset in new[] { -1, 0, 1 }
            select unchecked(sign * (1 << k) + offset)).Distinct().ToArray();

        // A bound must cover concrete terminating runs, including faults.
        // Roslyn branches back into the loop body. The source lowering jumps
        // back after the body, so a fault inside it skips the last jump.
        int entered = image == null ? 0 : 1;
        Test("Signed", All / 2, 0, 30, x => x < 0 ? Diverge : Return);
        Test("Logical", All, 0, 31, _ => Return);
        Test("Spin", 0, 0, null, _ => Diverge);
        Test("Flip", 1, 1, entered, x => x == 0 ? Return : x == int.MinValue ? Overflow : Diverge);
        Test("Fault", 0, All, 1, _ => Overflow);
        // Wrapping visits four words with the same low 30 bits. With checked addition
        // only the three nonpositive multiples can reach zero before the first overflow.
        Test("Quarter", 4, 0, 3, x => x % Step == 0 ? Return : Diverge);
        Test("Checked", 3, All - 3, 3 + entered, x => x <= 0 && x % Step == 0 ? Return : Overflow);
        Test("Late", 1, All / 2 - 1, 30 + entered, x => x == 0 ? Return : x > 0 ? Overflow : Diverge);
        // Every negative except -1 has a zero bit. Shifting off the low ones
        // exposes an even negative, whose logical shift makes it positive.
        // At -2^30 - 1 this takes 30 shifts to -2, one to MaxValue and 31 to zero.
        Test("Nested", All - 1, 0, 62, x => x == -1 ? Diverge : Return);
        Test("Two", All / 2 + 1, All / 2 - 1, 31, x => x > 0 ? Overflow : Return);
        Test("Flag", All, 0, 2, _ => Return); // x stays unchanged on the first iteration, y does not.
        Test("Counter", 4, All - 4, 2 + entered, x => x is >= 0 and <= 3 ? Return : Overflow);
        Test("Guard", All, 0, 1, _ => Return);
        Test("Stack", All, 0, 0, _ => Return);

        foreach (var method in new[] { "Call", "Ref", "Args", "NoArgs", "Wrong", "Field" })
            Unknown(session.AnalyzeTermination("D." + method), $"{origin} {method}");
        // Wrapping +1 always reaches zero. Starting at 1 takes 2^32 - 1 steps.
        // A partial fixed point must not certify the remaining inputs as divergent.
        var limited = new AnalysisSession(source, image, new(2_000));
        Unknown(limited.AnalyzeTermination("D.Slow"), $"{origin} incomplete fixed point");

        void Test(string name, ulong returns, ulong overflows, int? jumps, Func<int, TerminationKind> expected)
        {
            var s = session.AnalyzeTermination("D." + name);
            if (!s.Complete) throw new InvalidOperationException($"{origin} {name}: {s.Reason}");
            if (s.BackwardJumpBound.HasValue != jumps.HasValue || s.BackwardJumpBound < jumps)
                throw new InvalidOperationException($"{origin} {name}: jump bound {s.BackwardJumpBound}, witness {jumps}");
            if (s.Count(Return) != returns || s.Count(Overflow) != overflows || s.Count(Diverge) != All - returns - overflows)
                throw new InvalidOperationException($"{origin} {name}: {s.Count(Return)}/{s.Count(Overflow)}/{s.Count(Diverge)}");
            foreach (var kind in new[] { Return, Overflow, Diverge })
            {
                var set = s.Condition(kind);
                bool exists = set.TryGetExample(out int input);
                if (exists != (s.Count(kind) != 0) || exists && (!set.Contains(input) || expected(input) != kind) ||
                    !Matches(set, kind, expected)) throw new InvalidOperationException($"{origin} {name} {kind} condition");
            }
            foreach (int x in samples)
                if (s.Classify(x) != expected(x))
                    throw new InvalidOperationException($"{origin} {name}({x}): expected {expected(x)}, got {s.Classify(x)}");
        }
    }

    // Outside these eight values the hand-derived expectations above depend only
    // on the sign. Check every terminal path against both sign regions, counting
    // the completions of its fixed bits to decide if any ordinary values remain.
    private static bool Matches(TerminationCondition set, TerminationKind kind, Func<int, TerminationKind> expected)
    {
        int[] special = [int.MinValue, -Step, -1, 0, 1, 2, 3, Step];
        return Visit(set.Root, int.MinValue, 0, 5) && Visit(set.Root, int.MinValue, int.MinValue, -5);

        bool Visit(int id, int mask, int bits, int representative)
        {
            if (id > 1)
            {
                var node = set.Nodes[id - 2];
                int flag = 1 << node.Bit;
                if ((mask & flag) != 0) return Visit((bits & flag) == 0 ? node.Zero : node.One, mask, bits, representative);
                return Visit(node.Zero, mask | flag, bits, representative) &&
                    Visit(node.One, mask | flag, bits | flag, representative);
            }
            bool Agrees(int x) => (expected(x) == kind) == (id == 1);
            var exceptions = special.Where(x => (x & mask) == bits).ToArray();
            ulong size = 1UL << BitOperations.PopCount((uint)~mask);
            return exceptions.All(Agrees) && (size == (ulong)exceptions.Length || Agrees(representative));
        }
    }

    private static void Unknown(TerminationSummary s, string test)
    {
        if (s.Complete || string.IsNullOrWhiteSpace(s.Reason) || s.BackwardJumpBound.HasValue)
            throw new InvalidOperationException(test);
        Reject(() => s.Classify(0));
        foreach (var kind in new[] { Return, Overflow, Diverge })
        {
            Reject(() => s.Count(kind));
            Reject(() => s.Condition(kind));
        }

        void Reject(Action query)
        {
            try { query(); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException($"{test}: partial result exposed");
        }
    }
}
