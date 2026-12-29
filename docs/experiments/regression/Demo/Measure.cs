using System.Diagnostics;

internal static class Measure
{
    public static void Run(bool reverse)
    {
        Console.WriteLine("lane,pair,method,iterations,ns,bytes,gen0");
        foreach (var lane in new[] { Lane.Sync, Lane.Inline, Lane.Delayed })
        {
            Sample(lane, -1, "hand", Hand.Run);
            Sample(lane, -1, "generated", Regression.Run);
            for (int i = 0; i < 12; i++)
            {
                bool handFirst = (i % 2 == 0) != reverse;
                if (handFirst) Sample(lane, i, "hand", Hand.Run);
                Sample(lane, i, "generated", Regression.Run);
                if (!handFirst) Sample(lane, i, "hand", Hand.Run);
            }
        }
    }

    static void Sample(Lane lane, int pair, string method, Action<Lane> test)
    {
        const int count = 4096;
        int gen0 = GC.CollectionCount(0);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) test(lane);
        long ticks = Stopwatch.GetTimestamp() - start;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (pair >= 0)
            Console.WriteLine($"{lane},{pair},{method},{count},{ticks * 1e9 / Stopwatch.Frequency / count:F3},{(double)bytes / count:F6},{GC.CollectionCount(0) - gen0}");
    }
}
