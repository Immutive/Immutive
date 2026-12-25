using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace HistoryStudy;

internal static class Measurements
{
    private const int Circuits = 16;
    private const int Rounds = 11;
    private readonly record struct Sample(double Ns, long Allocated, int Hits, int Collections);
    private readonly record struct Heap(long WithCache, long History, long Released, double Entries);

    internal static void Run(string file, IEnumerable<Trace> cases)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var csv = new StreamWriter(file);
        csv.WriteLine("source,rows,gap,saves,mode,nsPerSave,allocatedPerSave,hits,entries,roots,rowsByRef,namesByRef,bothB,historyB,releasedB,gen0,nsRounds,bothRounds,historyRounds");
        var random = new Random(863);
        foreach (var trace in cases)
        {
            var modes = Modes(trace).ToArray();
            var samples = modes.ToDictionary(m => m, _ => new List<Sample>());
            var order = modes.ToArray();
            foreach (var mode in modes) Time(trace, mode);
            for (int i = 0; i < Rounds; i++)
            {
                random.Shuffle(order);
                foreach (var mode in order)
                {
                    GC.Collect();
                    samples[mode].Add(Time(trace, mode));
                }
            }
            foreach (var mode in modes)
            {
                var times = samples[mode];
                var heaps = Enumerable.Range(0, 3).Select(_ => Retained(trace, mode)).ToArray();
                var ids = Acceptance.Inspect(Replay.Run(trace, mode).Book);
                double ns = times.Select(x => x.Ns).Order().ElementAt(Rounds / 2);
                double bytes = times.Select(x => x.Allocated).Order().ElementAt(Rounds / 2) / (double)trace.Count;
                int hits = times.Select(x => x.Hits).Order().ElementAt(Rounds / 2);
                double entries = heaps.Select(x => x.Entries).Order().ElementAt(1);
                double both = heaps.Select(x => x.WithCache).Order().ElementAt(1) / (double)Circuits;
                double history = heaps.Select(x => x.History).Order().ElementAt(1) / (double)Circuits;
                double released = heaps.Select(x => x.Released).Order().ElementAt(1) / (double)Circuits;
                csv.WriteLine($"{trace.Source},{trace.Rows},{trace.Gap},{trace.Count},{mode},{ns:F2},{bytes:F2},"
                    + $"{hits},{entries:F2},{ids.Roots},{ids.Rows},{ids.Names},{both:F2},{history:F2},{released:F2},"
                    + $"{times.Sum(x => x.Collections)},{string.Join('|', times.Select(x => x.Ns.ToString("F2")))},"
                    + $"{string.Join('|', heaps.Select(x => x.WithCache))},{string.Join('|', heaps.Select(x => x.History))}");
            }
            csv.Flush();
            Console.Error.WriteLine($"{trace.Source} rows={trace.Rows} gap={trace.Gap} saves={trace.Count}");
        }
    }

    private static IEnumerable<Mode> Modes(Trace t)
    {
        foreach (var m in Enum.GetValues<Mode>())
        {
            if (m is Mode.Last8 or Mode.Last21 or Mode.Last22 && t.Gap is 0 or 2) continue;
            yield return m;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Sample Time(Trace trace, Mode mode)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        int gc = GC.CollectionCount(0);
        long begin = Stopwatch.GetTimestamp();
        var session = Replay.Run(trace, mode);
        long elapsed = Stopwatch.GetTimestamp() - begin;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        GC.KeepAlive(session);
        return new(elapsed * 1e9 / Stopwatch.Frequency / trace.Count, allocated, session.Hits, GC.CollectionCount(0) - gc);
    }

    // No visited-object sets, draft sessions or lookup instrumentation in these roots.
    // Drop only the pools, then the histories. Keep trace and harness array throughout.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Heap Retained(Trace trace, Mode mode)
    {
        var live = new Replay[Circuits];
        long before = HeapBytes();
        Populate(trace, mode, live);
        long both = HeapBytes() - before;
        double entries = DiscardCaches(live);
        long history = HeapBytes() - before;
        Array.Clear(live);
        long released = HeapBytes() - before;
        GC.KeepAlive(live);
        GC.KeepAlive(trace);
        return new(both, history, released, entries);
    }

    private static long HeapBytes()
    {
        Acceptance.Collect();
        return GC.GetTotalMemory(true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Populate(Trace trace, Mode mode, Replay[] live)
    {
        for (int i = 0; i < live.Length; i++) live[i] = Replay.Run(trace, mode);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double DiscardCaches(Replay[] live)
    {
        int n = 0;
        foreach (var item in live)
        {
            n += item.Entries;
            item.Drop();
        }
        return (double)n / live.Length;
    }
}
