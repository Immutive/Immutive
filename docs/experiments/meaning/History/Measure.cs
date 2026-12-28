using System.Diagnostics;

static class Flat
{
    public static Violation? Replay(int opening, Step[] events, out int level, int at = -1, int amount = 0)
    {
        level = opening;
        for (int i = 0; i < events.Length; i++)
        {
            var e = events[i];
            long next = (long)level + (i == at ? amount : e.Amount);
            if (e.Spill && next > e.Max) next = e.Max;
            if (next < e.Min || next > e.Max) return new(i, next);
            level = (int)next;
        }
        return null;
    }

    // Replay a known valid prefix, then propagate the allowed interval backwards.
    public static Interval AllowedAt(int opening, Step[] events, int at)
    {
        long level = opening, min = int.MinValue, max = int.MaxValue;
        for (int i = 0; i < at; i++) level = Math.Min(level + events[i].Amount, events[i].Max);
        for (int i = events.Length - 1; i >= at; i--)
        {
            var e = events[i];
            long offset = i == at ? level : e.Amount;
            min = Math.Max(int.MinValue, Math.Max(e.Min, min) - offset);
            max = e.Spill && e.Max <= max ? int.MaxValue
                : Math.Min(int.MaxValue, Math.Min(e.Max, max) - offset);
        }
        return new((int)min, (int)max);
    }
}

static class Measure
{
    public static void Run()
    {
        Console.WriteLine("Median of 5, ns/op and allocated bytes/op. Each edit branches from the same input.");
        Console.WriteLine("     N  layout              build            accept            reject            bounds");
        foreach (int n in new[] {32, 4096, 65536})
        {
            var events = new Step[n];
            for (int j = 0; j < n; j++)
                events[j] = new(j % 2 == 0 ? +1 : -1, 0, 100, Spill: j % 31 == 0);
            int count = Math.Max(64, 524288 / n);
            int At(int j) => ((j % 64) * 7919) % n;
            int Copy(int at, int amount)
            {
                // Like the tree, validate before copying and retain the old snapshot.
                var error = Flat.Replay(50, events, out int final, at, amount);
                if (error.HasValue) return error.Value.Index;
                var copy = events.AsSpan().ToArray();
                if (at >= 0) copy[at] = copy[at] with { Amount = amount };
                GC.KeepAlive(copy);
                return final;
            }
            Console.WriteLine($"{n,6}  flat   {Time(count, _ => Copy(-1, 0))} " +
                $"{Time(count, j => Copy(At(j), 2))} {Time(count, j => Copy(At(j), -200))} " +
                $"{Time(count, j => Flat.AllowedAt(50, events, At(j)).Min)}");
            foreach (int blockSize in new[] { 1, 16, 64 })
            {
                History Build() => History.Create(50, events, blockSize);
                var history = Build();
                int Edit(int at, int amount)
                {
                    var changed = history.Change(at, amount, out var error);
                    GC.KeepAlive(changed);
                    return changed?.Final ?? error!.Value.Index;
                }
                for (int j = 0; j < 64; j++)
                    if (Edit(At(j), 2) != Copy(At(j), 2) || Edit(At(j), -200) != Copy(At(j), -200)
                        || history.AllowedAt(At(j)) != Flat.AllowedAt(50, events, At(j)))
                        throw new InvalidOperationException("Snapshot mismatch");
                Console.WriteLine($"{n,6}  B={blockSize,-3}  {Time(count / 8, _ => Build().Final)} " +
                    $"{Time(16384, j => Edit(At(j), 2))} {Time(16384, j => Edit(At(j), -200))} " +
                    $"{Time(16384, j => history.AllowedAt(At(j)).Min)}");
            }
        }
    }

    static string Time(int count, Func<int,int> run)
    {
        double[] elapsed = new double[5];
        long[] allocated = new long[5];
        long checksum = 0;
        for (int r = -1; r < elapsed.Length; r++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int j = 0; j < count; j++) checksum += run(j);
            long end = Stopwatch.GetTimestamp(), after = GC.GetAllocatedBytesForCurrentThread();
            if (r < 0) continue;
            elapsed[r] = (end - start) * 1e9 / Stopwatch.Frequency / count;
            allocated[r] = (after - before) / count;
        }
        GC.KeepAlive(checksum);
        Array.Sort(elapsed);
        Array.Sort(allocated);
        return $"{elapsed[2],8:F0}/{allocated[2],8}";
    }
}
