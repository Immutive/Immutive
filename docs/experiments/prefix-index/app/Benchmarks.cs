using System.Diagnostics;
using System.Globalization;
using Immutive.PrefixSums;

internal static class Benchmarks
{
    private readonly record struct Change(int Index, long Value, int Expected);

    public static void Run(string file)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var output = new StreamWriter(file);
        output.WriteLine("scenario,rows,method,round,builds,build_ns,build_alloc_B,retained_B,edits,edit_ns,edit_alloc_B,gen0,gen1,gen2");
        foreach (int rows in new[] { 16, 4096, 1_000_000 })
        {
            var input = new long[rows];
            for (int i = 0; i < rows; i++)
                input[i] = Initial(i);
            foreach (var (scenario, max) in new[] { ("late", rows * 3 / 4), ("none", 2 * rows), ("first", 1) })
            {
                int edits = rows == 16 ? 65_536 : rows == 4096 || scenario == "first" ? 4096 : 128;
                var changes = Changes(input, edits, max);
                int builds = rows == 16 ? 8192 : rows == 4096 ? 32 : 1;
                for (int round = 0; round <= 5; round++)
                {
                    for (int slot = 0; slot < 3; slot++)
                    {
                        switch ((round + slot) % 3)
                        {
                            case 0:
                                Measure("scan", a => (long[])a.Clone(),
                                    (a, i, v) => { a[i] = v; return a; }, a => Scan(a, max));
                                break;
                            case 1:
                                Measure("immutable", a => PrefixSumIndex.Create(a),
                                    (a, i, v) => a.SetItem(i, v), a => a.IndexOfFirstOutside(0, max));
                                break;
                            case 2:
                                Measure("hand", a => new MutableIndex(a),
                                    (a, i, v) => a.Set(i, v), a => a.Find(0, max));
                                break;
                        }
                    }

                    void Measure<T>(string method, Func<long[], T> create, Func<T, int, long, T> replace, Func<T, int> find)
                    {
                        long before = GC.GetTotalMemory(true);
                        long allocated = GC.GetAllocatedBytesForCurrentThread();
                        long start = Stopwatch.GetTimestamp();
                        T series = create(input);
                        for (int i = 1; i < builds; i++)
                            series = create(input);
                        double buildNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds / builds;
                        double buildBytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)builds;
                        long retained = GC.GetTotalMemory(true) - before;

                        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                        allocated = GC.GetAllocatedBytesForCurrentThread();
                        start = Stopwatch.GetTimestamp();
                        foreach (var change in changes)
                        {
                            series = replace(series, change.Index, change.Value);
                            if (find(series) != change.Expected)
                                throw new Exception($"Mismatching result from {method}");
                        }
                        double editNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds / edits;
                        double editBytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)edits;
                        if (round > 0)
                        {
                            output.WriteLine($"{scenario},{rows},{method},{round},{builds},{buildNs:F2},{buildBytes:F2}," +
                                $"{retained},{edits},{editNs:F2},{editBytes:F2},{GC.CollectionCount(0) - g0}," +
                                $"{GC.CollectionCount(1) - g1},{GC.CollectionCount(2) - g2}");
                        }
                        GC.KeepAlive(series);
                    }
                }
            }
        }
    }

    private static long Initial(int index) => (index & 1) == 0 ? 3 : -1;

    private static Change[] Changes(long[] input, int count, int max)
    {
        var values = (long[])input.Clone();
        var random = new Random(552);
        var changes = new Change[count];
        for (int j = 0; j < count; j++)
        {
            int i = random.Next(input.Length);
            long basis = Initial(i);
            long value = values[i] == basis ? basis + (i % 4 < 2 ? 1 : -1) : basis;
            values[i] = value;
            changes[j] = new Change(i, value, Scan(values, max));
        }
        return changes;
    }

    private static int Scan(long[] values, Int128 max)
    {
        Int128 sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            sum += values[i];
            if (sum < 0 || sum > max)
                return i;
        }
        return -1;
    }
}
