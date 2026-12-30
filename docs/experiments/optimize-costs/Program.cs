using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
#if EXPLAIN
using Immutive.Optimize;
#endif

readonly record struct Line(int Units);

static class Program
{
    static long Total(ImmutableList<Line> rows) => rows.Sum(r => (long)r.Units);

    static ImmutableList<Line> Start(int size) =>
        ImmutableList.CreateRange(Enumerable.Repeat(new Line(1), size));

    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Contains("paired"))
        {
            foreach (var (size, edits) in new[] { (16, 16384), (4096, 512), (1000000, 16) })
            {
                var input = Start(size);
                Sample(input, [], Work.Edit, edits, 0);
            }
            return;
        }
        bool quick = args.Contains("quick");
        var first = Start(4096);
        for (int i = 0; i < 3; i++) _ = GC.CollectionCount(i);
        long bytes = GC.GetAllocatedBytesForCurrentThread(), time = Stopwatch.GetTimestamp();
        long result = Total(first);
        double ns = Stopwatch.GetElapsedTime(time).TotalNanoseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (result != first.Count) throw new Exception("Cold sum");
        Console.WriteLine($"cold,{first.Count},{ns:F1},{allocated}");

        foreach (int n in quick ? new[] { 16, 4096 } : new[] { 16, 4096, 1_000_000 })
        {
            var input = Start(n);
            var versions = Enumerable.Range(1, 32).Select(k => input.SetItem(0, new Line(1 + k))).ToArray();
            int batch = quick ? 64 : n switch { 16 => 16384, 4096 => 512, _ => 8 };
            foreach (var workload in Enum.GetValues<Work>())
                Sample(input, versions, workload, batch, quick ? 0 : 15);
        }
        ParallelEdits(first, quick ? 64 : 2048);
        Retention(quick ? 256 : 50_000);
#if EXPLAIN
        var counts = Optimization.Current;
        if (counts.Hits == 0 || counts.Updates == 0 || counts.Scans == 0 || counts.Bypasses == 0)
            throw new Exception($"Missing automatic paths: {counts}");
        Console.WriteLine($"explain,{counts.Scans},{counts.Hits},{counts.Updates},{counts.Bypasses}");
#endif
    }

    enum Work { Hit, Miss, Set, Edit }

    // The repeated input is fixed. The unrelated snapshots carry no edit from one to the next.
    static void Run(ref ImmutableList<Line> rows, ref long sum, ImmutableList<Line>[] versions,
        Work workload, int offset, int batch, int step = 1)
    {
        int n = rows.Count;
        for (int i = offset; i < offset + batch; i++)
        {
            if (workload == Work.Miss)
            {
                int k = i % versions.Length;
                if (Total(versions[k]) != n + k + 1) throw new Exception("Miss");
                continue;
            }
            if (workload != Work.Hit)
            {
                int index = i % n;
                var value = new Line(1 + step * (1 + i / n));
#if HAND
                // A bounded Int32 count times an Int32 row cannot overflow Int64.
                if (workload == Work.Edit) sum += (long)value.Units - rows[index].Units;
#endif
                rows = rows.SetItem(index, value);
                if (workload == Work.Set) continue;
            }
#if !HAND
            sum = Total(rows);
#endif
            long expected = workload == Work.Hit ? n : n + (i + 1L) * step;
            if (sum != expected) throw new Exception($"Unexpected {workload} sum");
        }
        GC.KeepAlive(rows);
    }

    static void Sample(ImmutableList<Line> rows, ImmutableList<Line>[] versions, Work workload, int batch, int ms)
    {
        var warm = rows;
        long seed = Total(rows);
        Run(ref warm, ref seed, versions, workload, 0, 2);
        // Prime the actual answer, also allowing any bounded suspension to expire.
        for (int i = 0; i < 12; i++)
            if ((seed = Total(rows)) != rows.Count) throw new Exception("Seed");
        int calls = 0;
        long bytes = 0, ticks = 0;
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        do
        {
            long b = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            Run(ref rows, ref seed, versions, workload, calls, batch);
            ticks += Stopwatch.GetTimestamp() - start;
            bytes += GC.GetAllocatedBytesForCurrentThread() - b;
            calls += batch;
            if (ticks * 1000d / Stopwatch.Frequency < 1) batch *= 4;
        } while (ticks * 1000d / Stopwatch.Frequency < ms);
        Report(workload.ToString(), rows.Count, calls, ticks, bytes,
            GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
    }

    static void Report(string name, int size, long calls, long ticks, long bytes, int g0, int g1, int g2)
    {
        double ns = ticks * 1e9 / Stopwatch.Frequency / calls;
        Console.WriteLine($"time,{name},{size},{calls},{ns:F2},{(double)bytes / calls:F2},{g0},{g1},{g2}");
    }

    static void ParallelEdits(ImmutableList<Line> input, int batch)
    {
        using var ready = new CountdownEvent(2);
        using var gate = new ManualResetEventSlim();
        long[] bytes = new long[2];
        var workers = Enumerable.Range(0, 2).Select(id => new Thread(() =>
        {
            long seed = Total(input);
            if (seed != input.Count) throw new Exception("Parallel seed");
            ready.Signal();
            gate.Wait();
            long start = GC.GetAllocatedBytesForCurrentThread();
            var rows = input;
            Run(ref rows, ref seed, [], Work.Edit, 0, batch, id == 0 ? 1 : -1);
            bytes[id] = GC.GetAllocatedBytesForCurrentThread() - start;
        })).ToArray();
        foreach (var worker in workers) worker.Start();
        ready.Wait();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long time = Stopwatch.GetTimestamp();
        gate.Set();
        foreach (var worker in workers) worker.Join();
        Report("Parallel2", input.Count, 2 * batch, Stopwatch.GetTimestamp() - time, bytes[0] + bytes[1],
            GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
    }

    static void Retention(int batch)
    {
        var samples = Enumerable.Range(0, 64).Select(_ => new WeakReference(null)).ToArray();
        Session(samples, 64);
        long before = GC.GetTotalMemory(true);
        Session(samples, batch);
        long mid = GC.GetTotalMemory(true);
        Session(samples, batch);
        long after = GC.GetTotalMemory(true);
        int alive = samples.Count(w => w.IsAlive);
        Console.WriteLine($"heap,{batch},{before},{mid},{after},{samples.Length},{alive}");
        if (alive != 0) throw new Exception("Session retained a snapshot");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Session(WeakReference[] samples, int batch)
    {
        var rows = Start(1024);
        long sum = Total(rows);
        for (int i = 0; i < batch; i++)
        {
            int index = i % rows.Count;
            var value = new Line(2 + i / rows.Count);
#if HAND
            sum += (long)value.Units - rows[index].Units;
#endif
            rows = rows.SetItem(index, value);
#if !HAND
            sum = Total(rows);
#endif
            if (sum != rows.Count + i + 1L) throw new Exception("Session");
            samples[i % samples.Length].Target = rows;
        }
    }
}
