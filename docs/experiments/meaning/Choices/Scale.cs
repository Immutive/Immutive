using System.Diagnostics;
using System.Numerics;

// Ten independent interlocks. The parameter order groups all A's before the B's.
internal readonly partial record struct Board
{
    [Explore]
    public static bool Allows(
        bool A0, bool A1, bool A2, bool A3, bool A4, bool A5, bool A6, bool A7, bool A8, bool A9,
        bool B0, bool B1, bool B2, bool B3, bool B4, bool B5, bool B6, bool B7, bool B8, bool B9) =>
        !(A0 && B0) && !(A1 && B1) && !(A2 && B2) && !(A3 && B3) && !(A4 && B4) &&
        !(A5 && B5) && !(A6 && B6) && !(A7 && B7) && !(A8 && B8) && !(A9 && B9);
}

// The same family at 60 bits. Interleaved declarations also fit the naive order.
internal readonly partial record struct Wide
{
    [Explore]
    public static bool Allows(
        bool A0, bool B0, bool A1, bool B1, bool A2, bool B2, bool A3, bool B3, bool A4, bool B4,
        bool A5, bool B5, bool A6, bool B6, bool A7, bool B7, bool A8, bool B8, bool A9, bool B9,
        bool A10, bool B10, bool A11, bool B11, bool A12, bool B12, bool A13, bool B13, bool A14, bool B14,
        bool A15, bool B15, bool A16, bool B16, bool A17, bool B17, bool A18, bool B18, bool A19, bool B19,
        bool A20, bool B20, bool A21, bool B21, bool A22, bool B22, bool A23, bool B23, bool A24, bool B24,
        bool A25, bool B25, bool A26, bool B26, bool A27, bool B27, bool A28, bool B28, bool A29, bool B29) =>
        !(A0 && B0) && !(A1 && B1) && !(A2 && B2) && !(A3 && B3) && !(A4 && B4) &&
        !(A5 && B5) && !(A6 && B6) && !(A7 && B7) && !(A8 && B8) && !(A9 && B9) &&
        !(A10 && B10) && !(A11 && B11) && !(A12 && B12) && !(A13 && B13) && !(A14 && B14) &&
        !(A15 && B15) && !(A16 && B16) && !(A17 && B17) && !(A18 && B18) && !(A19 && B19) &&
        !(A20 && B20) && !(A21 && B21) && !(A22 && B22) && !(A23 && B23) && !(A24 && B24) &&
        !(A25 && B25) && !(A26 && B26) && !(A27 && B27) && !(A28 && B28) && !(A29 && B29);
}

// Mixed polarity, reversed operands, different syntactic forms.
internal readonly partial record struct Switches
{
    [Explore]
    public static bool Allows(bool A, bool B, bool C, bool D, bool E, bool F) =>
        !(D && A) && (!B || E) && (C || !F);
}

static class Scale
{
    internal static void Run()
    {
        CheckPairs();
        var wide = Wide.From(Wide.Field.All).Repair()!.Value;
        if (!wide.Example.Valid || wide.Count != (1UL << 30) || wide.MayChange != Wide.Field.All ||
            wide.MustChange != 0 || BitOperations.PopCount((ulong)wide.Example.Enabled) != 30)
            throw new Exception("60-bit summary mismatch");
        Console.WriteLine($"60 bits: {Wide.TestCount} tests, {wide.Count:N0} equally short repairs");
        var options = new Board().Freedom()!.Value;
        Console.WriteLine($"Board: {Board.TestCount} tests, {options.Count} maximum choices");
        if (options.Common != 0 || options.Union != Board.Field.All || options.Count != 1024)
            throw new Exception("Wrong freedom for independent pairs");
        // A full traversal is still feasible at 20 bits. Check the summary
        // of all nearest repairs, not just a lucky choice from a tie.
        var board = Board.From(Board.Field.All);
        var answer = board.Repair()!.Value;
        var expected = Scan(board);
        if (answer != expected || answer != Manual(board) || !answer.Example.Valid ||
            BitOperations.PopCount((ulong)answer.Example.Enabled) != 10)
            throw new Exception("Board scan mismatch");

        int loops = Board.TestCount > 256 ? 512 : 65536;
        Measure("Board.Repair / scan", 2, () => Scan(board));
        Measure("Board.Repair / handwritten", 65536, () => Manual(board));
        string mode = Board.Packed ? "packed" : "graph";
        Measure($"Board.Repair / {mode}", loops, () => board.Repair()!.Value);
        Measure($"Board.Freedom / {mode}", loops, () => new Board().Freedom()!.Value);
    }

    private static void CheckPairs()
    {
        // Compiled graph and word-level specialization must agree including
        // ties. Compare every legal argument tuple against literal enumeration.
        const int all = 63;
        int checks = 0;
        var safe = new bool[64,64];
        for (int x = 0; x <= all; x++)
        for (int f = 0; f <= all; f++)
        {
            safe[x,f] = true;
            for (int subset = f; ; subset = (subset - 1) & f)
            {
                if (!Switches.From((Switches.Field)(x ^ subset)).Valid) { safe[x,f] = false; break; }
                if (subset == 0) break;
            }
        }
        for (int x = 0; x <= all; x++)
        for (int keep = 0; keep <= all; keep++)
        for (int free = -1; free <= all; free++)
        {
            bool freedom = free < 0;
            if (!freedom && (free & keep) != 0) continue;
            var start = Switches.From((Switches.Field)x);
            int available = all & ~keep;
            Best expected = default;
            for (int d = 0; d <= all; d++)
            {
                if ((d & keep) != 0) continue;
                if (freedom ? !safe[x,available ^ d] : ((d & free) != 0 || !safe[x ^ d,free])) continue;
                ulong m = (ulong)d;
                expected = Best.Choose(expected, new(m,m,m,1));
            }
            Best actual = default;
            if (freedom && start.Freedom((Switches.Field)keep) is { } a)
                actual = new((ulong)available ^ (ulong)a.Free, (ulong)available ^ (ulong)a.Union,
                    (ulong)available ^ (ulong)a.Common, a.Count);
            if (!freedom && start.Prepare((Switches.Field)free, (Switches.Field)keep) is { } b)
                actual = new((ulong)x ^ (ulong)b.Example.Enabled, (ulong)b.MustChange, (ulong)b.MayChange, b.Count);
            if (actual != expected) throw new Exception($"Pair specialization mismatch {x} {keep} {free}");
            checks++;
        }
        Console.WriteLine($"Mixed polarities: {checks} queries agree, packed={Switches.Packed}");
    }

    // Direct lower-cost baseline for this board only, no pinned fields.
    private static Board.Change Manual(Board start)
    {
        ulong bits = (ulong)start.Enabled;
        ulong both = bits & (bits >> 10);
        return new(Board.From((Board.Field)(bits ^ both)), 0,
            (Board.Field)(both | (both << 10)), 1UL << BitOperations.PopCount(both));
    }

    private static Board.Change Scan(Board start)
    {
        var enabled = start.Enabled;
        ulong count = 0;
        int min = int.MaxValue;
        Board.Field one = 0, common = 0, union = 0;
        for (ulong bits = 0; bits <= (ulong)Board.Field.All; bits++)
        {
            var mask = (Board.Field)bits;
            int cost = BitOperations.PopCount(bits);
            if (cost > min || !Board.From(enabled ^ mask).Valid) continue;
            if (cost < min)
            {
                (min, count, one, common, union) = (cost, 1, mask, mask, mask);
                continue;
            }
            count++;
            common &= mask;
            union |= mask;
        }
        return new(Board.From(start.Enabled ^ one), common, union, count);
    }

    private static class Sink<T> where T : struct { public static T Value; }

    private static void Measure<T>(string name, int n, Func<T> query) where T : struct
    {
        double[] times = new double[5];
        long[] allocations = new long[5];
        T expected = query();
        for (int i = -1; i < 5; i++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < n; j++) Sink<T>.Value = query();
            if (i < 0) continue;
            times[i] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
            allocations[i] = (GC.GetAllocatedBytesForCurrentThread() - bytes) / n;
        }
        if (!EqualityComparer<T>.Default.Equals(expected, Sink<T>.Value)) throw new Exception("Timed query mismatch");
        Array.Sort(times);
        Array.Sort(allocations);
        Console.WriteLine($"{name}: {times[2]:N1} ns, {allocations[2]} B/query");
    }
}
