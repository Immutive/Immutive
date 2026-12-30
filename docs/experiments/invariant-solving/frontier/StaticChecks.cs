using System;
using System.Diagnostics;
using Pair = (int, int);
using PackInput = (int Demand, int FiveLimit, int EightLimit);

public static class StaticChecks
{
    const int Max = 1_000_000_000, MaxFive = 200_000_000, MaxEight = 120_000_000;
    const int Seed = 456, Samples = 16_384;

    // Maximize Eight to minimize Five, and vice versa. Five consecutive values
    // of Eight visit every residue modulo 5, since 8 and 5 are coprime.
    static Pair? HandPack(int demand, int f, int e, bool maximize)
    {
        if (demand < 0 || demand > Max || f < 0 || f > MaxFive || e < 0 || e > MaxEight)
            return null;
        int lo = Math.Max(0, (demand - 5 * f + 7) / 8);
        int hi = Math.Min(e, demand / 8);
        for (int step = 0; step < 5 && step <= hi - lo; step++)
        {
            int eight = maximize ? lo + step : hi - step;
            int rest = demand - 8 * eight;
            if (rest % 5 == 0) return (rest / 5, eight);
        }
        return null;
    }

    // For each order, packing forward/backward simultaneously minimizes/maximizes
    // both starts. Compare the two schedules in the requested lexicographic order.
    static Pair? HandShift(int earliest, int deadline, bool maximize)
    {
        if (earliest < 0 || earliest > Max || deadline < 0 || deadline > Max)
            return null;
        static int Next(int t, int length) => t < 35 && t + length > 25 ? 35 : t;
        static int Prev(int t, int length) => (t > 25 && t - length < 35 ? 25 : t) - length;

        Pair? best = null;
        for (int order = 0; order < 2; order++)
        {
            var (a, b) = order == 0 ? (5, 8) : (8, 5);
            int x, y;
            if (maximize)
            {
                y = Prev(deadline, b);
                x = Prev(y, a);
                if (x < earliest) continue;
            }
            else
            {
                x = Next(earliest, a);
                y = Next(x + a, b);
                if (y + b > deadline) continue;
            }
            Pair pick = order == 0 ? (x, y) : (y, x);
            if (best is null || (maximize ? pick.CompareTo(best.Value) > 0 : pick.CompareTo(best.Value) < 0))
                best = pick;
        }
        return best;
    }

    static bool CheckPack(PackInput input, bool exhaustive = false)
    {
        var (d, f, e) = input;
        var low = Generated.PackMin(d, f, e);
        var high = Generated.PackMax(d, f, e);
        var expected = (HandPack(d, f, e, false), HandPack(d, f, e, true));
        if ((low, high) != expected)
            throw new Exception($"Pack {input}: generated {(low, high)}, reference {expected}");
        if (low is { } l && !Pack.TryCreate(d, f, e, l.Item1, l.Item2, out _, out _) ||
            high is { } h && !Pack.TryCreate(d, f, e, h.Item1, h.Item2, out _, out _))
            throw new Exception($"Pack {input}: factory rejected an endpoint");
        if (exhaustive)
        {
            Pair? first = null, last = null;
            for (int five = 0; five <= 9; five++)
            for (int eight = 0; eight <= 9; eight++)
                if (Pack.TryCreate(d, f, e, five, eight, out _, out _))
                {
                    first ??= (five, eight);
                    last = (five, eight);
                }
            if ((low, high) != (first, last))
                throw new Exception($"Pack {input}: generated {(low, high)}, exhaustive {(first, last)}");
        }
        return low.HasValue;
    }

    static bool CheckShift(int earliest, int deadline, bool exhaustive = false)
    {
        var low = Generated.ShiftMin(earliest, deadline);
        var high = Generated.ShiftMax(earliest, deadline);
        var expected = (HandShift(earliest, deadline, false), HandShift(earliest, deadline, true));
        if ((low, high) != expected)
            throw new Exception($"Shift {(earliest, deadline)}: generated {(low, high)}, reference {expected}");
        if (low is { } l && !Shift.TryCreate(earliest, deadline, l.Item1, l.Item2, out _, out _) ||
            high is { } h && !Shift.TryCreate(earliest, deadline, h.Item1, h.Item2, out _, out _))
            throw new Exception($"Shift {(earliest, deadline)}: factory rejected an endpoint");
        if (exhaustive)
        {
            Pair? first = null, last = null;
            for (int x = 0; x <= 48; x++)
            for (int y = 0; y <= 48; y++)
                if (Shift.TryCreate(earliest, deadline, x, y, out _, out _))
                {
                    first ??= (x, y);
                    last = (x, y);
                }
            if ((low, high) != (first, last))
                throw new Exception($"Shift {(earliest, deadline)}: generated {(low, high)}, exhaustive {(first, last)}");
        }
        return low.HasValue;
    }

    static void Exhaustive()
    {
        int packs = 0, shifts = 0;
        var timer = Stopwatch.StartNew();
        for (int d = 0; d <= 117; d++)
        for (int f = 0; f <= 9; f++)
        for (int e = 0; e <= 9; e++)
            if (CheckPack((d, f, e), true)) packs++;
        Console.WriteLine($"Pack exhaustive: {packs}/{118 * 10 * 10} feasible, {118 * 10 * 10 * 10 * 10} tuples, {timer.Elapsed.TotalMilliseconds:F1} ms");
        timer.Restart();
        for (int start = 0; start <= 48; start++)
        for (int end = 0; end <= 48; end++)
            if (CheckShift(start, end, true)) shifts++;
        Console.WriteLine($"Shift exhaustive: {shifts}/{49 * 49} feasible, {49 * 49 * 49 * 49} tuples, {timer.Elapsed.TotalMilliseconds:F1} ms");
    }

    static void Boundaries()
    {
        PackInput[] packs = [
            (Max, MaxFive, MaxEight), (Max, MaxFive, 0), (Max, MaxFive - 1, 0),
            (8 * MaxEight, 0, MaxEight), (Max - 1, MaxFive, MaxEight),
            (-1, 0, 0), (Max + 1, MaxFive, MaxEight), (0, -1, 0), (5, MaxFive + 1, 0),
            (0, 0, -1), (8, 0, MaxEight + 1), (int.MaxValue, int.MaxValue, int.MaxValue)
        ];
        (int, int)[] shifts = [
            (12, 25), (20, 43), (17, 40), (25, 48), (Max - 13, Max), (Max - 12, Max),
            (-1, 48), (Max + 1, Max), (0, -1), (0, Max + 1), (int.MinValue, int.MaxValue)
        ];
        foreach (var p in packs) CheckPack(p);
        foreach (var (a, b) in shifts) CheckShift(a, b);
        Console.WriteLine($"Boundary and range checks: Pack {packs.Length}, Shift {shifts.Length}");
    }

    static PackInput[] Sample()
    {
        var random = new Random(Seed);
        var rows = new PackInput[Samples];
        int packs = 0, shifts = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            int f = random.Next(MaxFive + 1);
            int e = random.Next(Math.Min(MaxEight, (Max - 5 * f) / 8) + 1);
            int d = 5 * f + 8 * e;
            rows[i] = (i % 4) switch
            {
                0 => (d, f, e), // Unique solution using all capacity.
                1 => (d, random.Next(f, MaxFive + 1), random.Next(e, MaxEight + 1)),
                2 => (Math.Max(1, d), Math.Max(0, f - 1), Math.Max(0, e - 1)), // Too little capacity.
                _ => (random.Next(Max + 1), random.Next(MaxFive + 1), random.Next(MaxEight + 1))
            };
            if (CheckPack(rows[i])) packs++;
            int start = random.Next(Max - 30 + 1);
            int end = i % 2 == 0 ? random.Next(Max + 1) : start + random.Next(31);
            if (CheckShift(start, end)) shifts++;
        }
        Console.WriteLine($"Large inputs (seed {Seed}): Pack {packs}/{Samples} feasible, Shift {shifts}/{Samples} feasible");
        return rows;
    }

    static void Bench(PackInput[] rows)
    {
        const int passes = 4;
        (double Ms, long Checksum) Measure(Func<int, int, int, Pair?> pick)
        {
            long sum = 0;
            long start = Stopwatch.GetTimestamp();
            for (int pass = 0; pass < passes; pass++)
            foreach (var (d, f, e) in rows)
                sum += pick(d, f, e) is { } p ? p.Item1 + 31L * p.Item2 : -1;
            return (Stopwatch.GetElapsedTime(start).TotalMilliseconds, sum);
        }

        Func<int, int, int, Pair?> hand = (d, f, e) => HandPack(d, f, e, true);
        Func<int, int, int, Pair?> generated = Generated.PackMax;
        double[] a = new double[7], b = new double[7];
        long checksum = 0;
        for (int round = -2; round < a.Length; round++)
        {
            bool handFirst = round % 2 == 0;
            var first = Measure(handFirst ? hand : generated);
            var second = Measure(handFirst ? generated : hand);
            if (first.Checksum != second.Checksum) throw new Exception("PackMax checksum");
            checksum = first.Checksum;
            if (round >= 0) (a[round], b[round]) = handFirst ? (first.Ms, second.Ms) : (second.Ms, first.Ms);
        }
        Array.Sort(a);
        Array.Sort(b);
        Console.WriteLine($"PackMax median of 7 / {rows.Length * passes} calls: handwritten {a[3]:F3} ms, generated {b[3]:F3} ms, checksum {checksum}");
    }

    public static void Run()
    {
        Exhaustive();
        Boundaries();
        Bench(Sample());
    }
}
