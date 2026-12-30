using System.Numerics;
using System.Runtime.CompilerServices;
using Immutive.PrefixSums;

static class Checks
{
    private static int cases;

    public static void Run()
    {
        Check([], 0, 0);
        Check([3], 2, 3); // The empty prefix is not an observation.
        Check([-3], -3, -2);
        Check([8, -9, 5], 0, 10);
        Check([8, -3, 5], 0, 10);
        Check([500, -800, 600], -200, Int128.MaxValue);
        Check([600, -800, 600], -200, Int128.MaxValue);
        Check([long.MaxValue, 1, -1], long.MinValue, long.MaxValue);
        Check([long.MinValue, -1, 1], long.MinValue, long.MaxValue);
        Check([long.MaxValue, long.MaxValue, -1], Int128.MinValue, Int128.MaxValue);
        Check([long.MinValue, long.MinValue, 1], Int128.MinValue, Int128.MaxValue);

        var original = new long[] { 1, 2 };
        var snapshot = PrefixSumIndex.Create(original);
        original[0] = -1;
        Require(snapshot[0] == 1 && snapshot.Total == 3);
        Require(snapshot.SetItem(0, 2)[0] == 2 && snapshot[0] == 1);
        foreach (var series in new[] { PrefixSumIndex.Create([]), snapshot })
        {
            Throws<ArgumentException>(() => series.IndexOfFirstOutside(5, 4));
            foreach (int index in new[] { -1, series.Count, int.MaxValue })
            {
                Throws<ArgumentOutOfRangeException>(() => _ = series[index]);
                Throws<ArgumentOutOfRangeException>(() => series.SetItem(index, 1));
            }
        }

        // Force both boundaries on each side of a leaf and its ancestors.
        var data = new long[513];
        var zero = PrefixSumIndex.Create(data);
        for (int i = 0; i < data.Length; i++)
        {
            foreach (long value in new[] { long.MinValue, long.MaxValue })
            {
                data[i] = value;
                Verify(zero.SetItem(i, value), data, -1, 1);
            }
            data[i] = 0;
        }
        Verify(zero, data, 0, 0);

        var random = new Random(552);
        foreach (int length in new[] { 1, 2, 15, 31, 32, 33, 63, 64, 65, 95, 96, 97, 127, 128, 129, 1023, 4097 })
        {
            var values = new long[length];
            var series = PrefixSumIndex.Create(values);
            for (int step = 0; step < 350; step++)
            {
                int i = random.Next(length);
                long value = step < 100 ? random.Next(-200, 201) : random.Next(4) switch
                {
                    0 => long.MaxValue,
                    1 => long.MinValue,
                    2 => random.NextInt64(long.MinValue, long.MaxValue),
                    _ => random.Next(-5, 6)
                };
                var previous = series;
                long before = values[i];
                values[i] = value;
                series = series.SetItem(i, value);
                Require(previous[i] == before);
                Require(previous.Total + value - before == series.Total);
                Int128 width = step < 100 ? 100 : (Int128)long.MaxValue * random.Next(1, 10);
                Verify(series, values, -width + random.Next(-50, 51), width + random.Next(-50, 51));
            }
        }

        var million = new long[1_000_000];
        Array.Fill(million, long.MaxValue);
        Check(million, 0, (Int128)long.MaxValue * 999_999);

        Parallel.For(0, data.Length, i =>
        {
            var fork = zero.SetItem(i, 1);
            Require(fork.IndexOfFirstOutside(0, 0) == i && zero.Total == 0);
        });

        var (latest, old) = EditRepeatedly();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Require(old.All(w => !w.IsAlive));
        GC.KeepAlive(latest);
        Console.WriteLine($"Passed {cases} snapshots, parallel branches and {old.Length} released old versions.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (PrefixSumIndex, WeakReference[]) EditRepeatedly()
    {
        var series = PrefixSumIndex.Create(new long[4096]);
        var old = new WeakReference[100];
        for (int i = 0; i < 100_000; i++)
        {
            if (i % 1_000 == 0)
                old[i / 1_000] = new WeakReference(series);
            series = series.SetItem(i % series.Count, i + 1);
        }
        return (series, old);
    }

    private static void Check(long[] values, Int128 min, Int128 max)
        => Verify(PrefixSumIndex.Create(values), values, min, max);

    private static void Verify(PrefixSumIndex series, long[] values, Int128 min, Int128 max)
    {
        cases++;
        BigInteger sum = 0;
        int first = -1, overflow = -1;
        Require(series.Count == values.Length);
        for (int i = 0; i < values.Length; i++)
        {
            Require(series[i] == values[i]);
            sum += values[i];
            if (first < 0 && (sum < (BigInteger)min || sum > (BigInteger)max))
                first = i;
            if (overflow < 0 && (sum < long.MinValue || sum > long.MaxValue))
                overflow = i;
        }
        Require((BigInteger)series.Total == sum);
        Require(series.IndexOfFirstOutside(min, max) == first);
        Require(series.IndexOfFirstOutside(long.MinValue, long.MaxValue) == overflow);
        if (overflow < 0)
            Require(series.CheckedSum() == (long)sum);
        else
            Throws<OverflowException>(() => series.CheckedSum());
    }

    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? condition = null)
    {
        if (!ok)
            throw new Exception($"Snapshot {cases}: {condition}");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Missing {typeof(T)}");
    }
}
