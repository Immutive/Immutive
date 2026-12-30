using System.Diagnostics;
using System.Globalization;
#if VALUES
using Rows = Immutive.ValueCollections.ValueList<Reading>;
#else
using System.Collections.Immutable;
using Rows = System.Collections.Immutable.ImmutableList<Reading>;
#endif
#if CHECK
using Immutive.Optimize;
#endif

#if IMM
[Immutive.Immutability.Immutable]
#endif
readonly record struct Reading(int Units);

sealed record Bill(Rows Rows, decimal Price)
{
    public Bill WithPrice(decimal price) => this with { Price = price };
}

static partial class Program
{
    const int Size = 4096;
    const int Steps = 512;

#if PURE
    [Immutive.Purity.Pure]
#endif
    static decimal Amount(long units, decimal price) => units * price;

    static long Total(Rows rows) => rows.Sum(row => (long)row.Units);

    static Bill Start()
    {
        var initial = Enumerable.Repeat(new Reading(10), Size);
#if VALUES
        return new(new Rows(initial), 0.25m);
#else
        return new(initial.ToImmutableList(), 0.25m);
#endif
    }

    // An edit is directed to a row that has not appeared earlier in the trace.
    // A correction of a second row always uses the adjacent, still untouched entry.
    static int Index(int step) => 2 * ((step * 727) % (Size / 2));
    static int Requested(int step) => (step % 16) switch
    {
        0 => -1,
        8 => 10000,
        _ => step * 53 % 10000
    };

    static decimal[] Expected()
    {
        var readings = Enumerable.Repeat(10, Size).ToArray();
        var expected = new decimal[Steps];
        decimal price = 0.25m;
        for (int i = 0; i < Steps; i++)
        {
            int k = Index(i);
            if (i % 4 == 1) price = (i + 1) / 100m;
            else if (Requested(i) is >= 0 and <= 9999)
            {
                readings[k] = Requested(i);
                if (i % 16 == 6) readings[k + 1] = 20;
            }
            expected[i] = price * readings.Sum();
        }
        return expected;
    }

    static void Run(decimal[] expected, int steps, bool report)
    {
        var current = Start();
        long initial = Total(current.Rows);
        if (initial != Size * 10L) throw new Exception("Initial total");
#if HAND
        long running = initial;
#endif
#if CHECK
        var before = Optimization.Current;
#endif
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        int rejected = 0;
        for (int i = 0; i < steps; i++)
        {
            if (i % 4 == 1)
            {
                decimal price = (i + 1) / 100m;
                current = i % 8 == 1 ? current with { Price = price } : current.WithPrice(price);
            }
            else if (Input.Try(Requested(i), out int units))
            {
                int k = Index(i);
#if HAND
                running += (long)units - current.Rows[k].Units;
#endif
                var rows = current.Rows.SetItem(k, new Reading(units));
                if (i % 16 == 6)
                {
#if HAND
                    running += 20L - rows[k + 1].Units;
#endif
                    rows = rows.SetItem(k + 1, new Reading(20));
                }
                current = current with { Rows = rows };
            }
            else rejected++;
#if HAND
            decimal amount = Amount(running, current.Price);
#else
            decimal amount = Amount(Total(current.Rows), current.Price);
#endif
            if (amount != expected[i]) throw new Exception($"Mismatch at {i}");
#if CHECK
            if (!decimal.GetBits(amount).SequenceEqual(decimal.GetBits(expected[i])))
                throw new Exception($"Different decimal representation at {i}");
#endif
        }
        var elapsed = Stopwatch.GetElapsedTime(start);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (rejected != steps / 8) throw new Exception("Invalid edit handling");
        if (!report) return;
#if CHECK
        var after = Optimization.Current;
        if (after.Hits - before.Hits + after.Scans - before.Scans + after.Updates - before.Updates +
            after.Bypasses - before.Bypasses != steps) throw new Exception("Incomplete trace");
        Console.WriteLine($"paths,{after.Scans - before.Scans},{after.Hits - before.Hits}," +
                          $"{after.Updates - before.Updates},{after.Bypasses - before.Bypasses}");
        if (after.Hits == before.Hits || after.Updates == before.Updates || after.Scans == before.Scans)
            throw new Exception("Missing paths");
#else
        Console.WriteLine($"run,{steps},{elapsed.TotalNanoseconds / steps:F2},{(double)allocated / steps:F2},{rejected},{expected[^1]}");
#endif
        GC.KeepAlive(current);
    }

    static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (!Input.Try(0, out var low) || low != 0 || !Input.Try(9999, out var high) || high != 9999 ||
            Input.Try(-1, out _) || Input.Try(10000, out _)) throw new Exception("Input boundary");
        var expected = Expected();
#if STEP
        CheckSteps(expected);
#else
        Run(expected, 64, false);
        Run(expected, Steps, true);
#endif
    }
}
