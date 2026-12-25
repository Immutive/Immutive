using System.Diagnostics;
using System.Runtime.CompilerServices;
using static GenericProbe.Checks;

namespace GenericProbe;

internal static class Measurements
{
    private const int Trials = 21;
    private const int HeapTrials = 3;
    private readonly record struct Timing(long Nanos, long Bytes, int Gen0);
    private readonly record struct Heap(long Both, long Output, int Roots, int Children);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Timing Measure(Workload input, Mode mode)
    {
        GC.Collect(2, GCCollectionMode.Forced, true);
        int collections = GC.CollectionCount(0);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var run = input.Read(mode);
        long elapsed = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        GC.KeepAlive(run);
        return new(elapsed * 1_000_000_000L / Stopwatch.Frequency, bytes, GC.CollectionCount(0) - collections);
    }

    private static long Live()
    {
        Collect();
        return GC.GetTotalMemory(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Heap Retained(Workload input, Mode mode)
    {
        long start = Live();
        var run = input.Read(mode);
        long both = Live() - start;
        GC.KeepAlive(run.Scope);
        run.Scope = null;
        long output = Live() - start;
        var counts = input.VerifyAll(mode, run);
        Require(both > 0 && output > 0);
        return new(both, output, counts.Parents, counts.Children);
    }

    private static long Median(IEnumerable<long> xs) => xs.Order().ElementAt(xs.Count() / 2);

    internal static void Run(string path)
    {
        using var writer = new StreamWriter(path);
        writer.WriteLine("format,scenario,n,loads,wireBytesPerFile,method,nsPerItem,allocatedB,bothB,outputB," +
            "roots,children,gc0,elapsedNsRounds,allocatedRounds,bothRounds,outputRounds");
        var random = new Random(75);
        foreach (var test in Scenario.Cases)
        foreach (var format in Enum.GetValues<Format>())
        {
            Console.WriteLine($"{test.Name} {format}");
            var input = new Workload(format, test);
            var modes = test.Modes;
            var stats = modes.ToDictionary(m => m, _ => new Timing[Trials]);
            var memory = modes.ToDictionary(m => m, _ => new Heap[HeapTrials]);
            foreach (var m in modes)
            {
                Measure(input, m);
                Retained(input, m);
            }
            for (int i = 0; i < Trials; i++)
            {
                random.Shuffle(modes);
                foreach (var m in modes) stats[m][i] = Measure(input, m);
            }
            for (int i = 0; i < HeapTrials; i++)
            {
                random.Shuffle(modes);
                foreach (var m in modes) memory[m][i] = Retained(input, m);
            }
            foreach (var m in test.Modes)
            {
                int n = test.Count * test.Loads;
                var runs = stats[m];
                var heap = memory[m];
                var time = runs.Select(t => t.Nanos).ToArray();
                var alloc = runs.Select(t => t.Bytes).ToArray();
                var both = heap.Select(t => t.Both).ToArray();
                var output = heap.Select(t => t.Output).ToArray();
                writer.WriteLine(string.Join(',', format, test.Name, n, test.Loads, input.WireLength, m,
                    (Median(time) / (double)n).ToString("F1"), Median(alloc), Median(both), Median(output),
                    heap[0].Roots, heap[0].Children, runs.Sum(t => t.Gen0), string.Join('|', time),
                    string.Join('|', alloc), string.Join('|', both), string.Join('|', output)));
            }
            writer.Flush();
        }
    }
}
