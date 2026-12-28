using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Batch = Immutive.Updates.UpdateBatch<string, BatchTests.Reading, BatchTests.Changes>;
using SensorIndex = Immutive.Updates.RowIndex<string, BatchTests.Reading>;

namespace BatchTests;

internal static class BatchComparison
{
    private const int Count = 1024, Position = 701, Amount = 44;
    private const string Key = "S0701";

    public static void Run()
    {
        var rows = Enumerable.Range(0, Count).Select(i => Reading.Create($"S{i:D4}", 2)).ToImmutableArray();
        // Same row references and order, different backing storage. Alternating
        // forces a cache miss without timing array construction or changing keys.
        var alternate = rows.ToBuilder().MoveToImmutable();
        if (alternate == rows) throw new InvalidOperationException("Expected distinct backing arrays");
        var rescan = Prepare();
        bool flip = false;
        var cached = Prepare();
        var shared = NewIndex();
        _ = Apply(Prepare(shared), rows);
        int position = Find(rows);
        (string Name, Func<ImmutableArray<Reading>> Run)[] cases =
        [
            ("Hand, full scan", () => Hand(rows, Find(rows))),
            ("Batch, new + Set + scan", () => Apply(Prepare(), rows)),
            ("Batch, reused + rescan", () => Apply(rescan, (flip = !flip) ? rows : alternate)),
            ("Hand, known position", () => Hand(rows, position)),
            ("Batch, cached TryApply", () => Apply(cached, rows)),
            ("Index, cold + new batch", () => Apply(Prepare(NewIndex()), rows)),
            ("Index, warm + new batch", () => Apply(Prepare(shared), rows))
        ];

        // Verify every row outside the timed loops.
        foreach (var test in cases)
        {
            var result = test.Run();
            if (result.Length != Count || result[Position].Sensor != Key ||
                result[Position].Value != Amount || rows[Position].Value != 2)
                throw new InvalidOperationException(test.Name);
            for (int i = 0; i < Count; i++)
                if (ReferenceEquals(rows[i], result[i]) != (i != Position))
                    throw new InvalidOperationException($"Unexpected sharing in {test.Name} at {i}");
            _ = Measure(test.Run);
        }

        const int rounds = 7;
        var samples = cases.Select(_ => new (double Ns, double Bytes)[rounds]).ToArray();
        for (int round = 0; round < rounds; round++)
        for (int j = 0; j < cases.Length; j++)
        {
            int i = (round + j) % cases.Length;
            samples[i][round] = Measure(cases[i].Run);
        }
        Console.WriteLine($"Replace 1 of {Count} rows, same row objects, {rounds} rounds, median per update");
        for (int i = 0; i < cases.Length; i++)
        {
            double time = samples[i].Select(x => x.Ns).Order().ElementAt(rounds / 2);
            double bytes = samples[i].Select(x => x.Bytes).Order().ElementAt(rounds / 2);
            Console.WriteLine($"{cases[i].Name,-25} {time,9:F1} ns  {bytes,8:F1} B");
        }
        MeasureRetention(rows);
        GC.KeepAlive(cases);
    }

    private static int Find(ImmutableArray<Reading> rows)
    {
        int match = -1;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Sensor != Key) continue;
            if (match >= 0) throw new InvalidOperationException("Duplicate sensor");
            match = i;
        }
        return match >= 0 ? match : throw new InvalidOperationException("Missing sensor");
    }

    private static ImmutableArray<Reading> Hand(ImmutableArray<Reading> rows, int index)
    {
        if (!Reading.TryCreate(rows[index].Sensor, Amount, out var next, out _) || next.Sensor != Key)
            throw new InvalidOperationException("Invalid replacement");
        return rows.SetItem(index, next);
    }

    private static SensorIndex NewIndex() => new(static r => r.Sensor);

    private static Batch Prepare(SensorIndex? index = null)
    {
        var batch = index is null ? new Batch(static r => r.Sensor) : index.CreateBatch<Changes>();
        Changes changes = default;
        changes.SetAmount(Amount);
        batch.Set(Key, changes);
        return batch;
    }

    private static ImmutableArray<Reading> Apply(Batch batch, ImmutableArray<Reading> rows) =>
        batch.TryApply(rows, out var next, out _) ? next : throw new InvalidOperationException("Batch failed");

    private static (double, double) Measure(Func<ImmutableArray<Reading>> run)
    {
        const int n = 1_500;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++) GC.KeepAlive(run()[Position]);
        return (Stopwatch.GetElapsedTime(start).TotalNanoseconds / n,
            (GC.GetAllocatedBytesForCurrentThread() - before) / (double)n);
    }

    // The holding array and immutable source predate the baseline. These are heap
    // estimates after full collections, separate from per-operation allocations.
    private static void MeasureRetention(ImmutableArray<Reading> rows)
    {
        var indexes = new SensorIndex[128];
        long before = GC.GetTotalMemory(true);
        WarmIndexes(indexes, rows);
        long warm = GC.GetTotalMemory(true);
        foreach (var index in indexes) index.Clear();
        long cleared = GC.GetTotalMemory(true);
        GC.KeepAlive(indexes);
        GC.KeepAlive(rows);
        Console.WriteLine($"Estimated retained B/index ({indexes.Length} indexes sharing one source): " +
            $"warm {(warm - before) / (double)indexes.Length:F1}, after Clear {(cleared - before) / (double)indexes.Length:F1}");
    }

    // Return before collecting so no transient batch or replacement array remains on the stack.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WarmIndexes(SensorIndex[] indexes, ImmutableArray<Reading> rows)
    {
        for (int i = 0; i < indexes.Length; i++)
        {
            indexes[i] = NewIndex();
            _ = Apply(Prepare(indexes[i]), rows);
        }
    }
}
