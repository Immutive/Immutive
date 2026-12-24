using System.Diagnostics;
using System.Runtime.CompilerServices;

// A single-thread experiment. Warm up and calibrate outside the recorded observations.
internal sealed class Measure(TextWriter csv, int n, string source, int rounds)
{
    private static double sink;
    private readonly Dictionary<string, List<(string Name, Func<int, double> Body, int Iterations)>> cases = [];

    public void Add(string operation, string name, Func<int, double> body)
    {
        if (!cases.TryGetValue(operation, out var group)) cases[operation] = group = [];
        // Compare the same probe sets. Expensive operations cycle through four seeds per round.
        int iterations = operation is "lookup" or "sequential" or "range" or "extract" or "interpolate" ? 1024 : 4;

        Batch(body, 1);
        while (iterations < (1 << 20) && Batch(body, iterations).Time < 3_000_000)
            iterations *= 2;
        group.Add((name, body, iterations));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (double Time, long Bytes) Batch(Func<int, double> body, int iterations, int startIndex = 0, int mask = 1023)
    {
        double total = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++) total += body(startIndex + (i & mask));
        long end = Stopwatch.GetTimestamp();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        sink = total;
        return ((end - start) * (1e9 / Stopwatch.Frequency), bytes);
    }

    public void Run()
    {
        for (int round = 0; round < rounds; round++)
        foreach (var (operation, group) in cases)
        {
            for (int i = 0; i < group.Count; i++)
            {
                int k = (i + round / 2) % group.Count;
                var (name, body, iterations) = group[round % 2 == 0 ? k : group.Count - k - 1];
                bool sampled = operation == "edit" || operation.StartsWith("total", StringComparison.Ordinal);
                var (time, bytes) = Batch(body, iterations, sampled ? round * 4 : 0, sampled ? 3 : 1023);
                csv.WriteLine($"{n},{source},{operation},{name},{round},{iterations},{time/iterations:F3},{(double)bytes/iterations:F2},");
            }
        }
        csv.Flush();
    }

    // Root array allocated before baseline. The source buffers also remain live at both endpoints.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Live(string op, string name, Func<object> make, int estimated)
    {
        int copies = Math.Clamp(2_097_152 / estimated, 3, 32768);
        GC.KeepAlive(make());
        var roots = new object[copies];
        for (int r = 0; r < 3; r++)
        {
            Array.Clear(roots);
            long before = GC.GetTotalMemory(true);
            for (int j = 0; j < copies; j++) roots[j] = make();
            long delta = GC.GetTotalMemory(true) - before;
            GC.KeepAlive(roots);
            csv.WriteLine($"{n},{source},{op},{name},{r},{copies},,,{(double)delta/copies:F2}");
        }
    }
}
