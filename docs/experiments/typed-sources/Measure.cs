using System.Diagnostics;

namespace Trial;

internal static class Measure
{
    private static bool timing;
    internal static bool Reverse { get; private set; }

    public static void Main(string[] args)
    {
        timing = args.Contains("--measure");
        Reverse = args.Contains("--reverse");
        Cases.Run();
        Console.WriteLine("Checks passed");
    }

    internal static void Case(string name, Func<int> operation)
    {
        int expected = operation();
        Console.WriteLine($"checked {name} {expected}");
        if (!timing) return;
        double[] times = new double[7];
        long[] sizes = new long[7];
        const int count = 2048;
        for (int i = -1; i < 7; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int n = 0; n < count; n++)
                if (operation() != expected) throw new InvalidOperationException(name);
            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            if (i < 0) continue;
            sizes[i] = (GC.GetAllocatedBytesForCurrentThread() - before) / count;
            times[i] = elapsed.TotalMicroseconds / count;
        }
        Array.Sort(times);
        Array.Sort(sizes);
        Console.WriteLine(FormattableString.Invariant($"sample {name} {expected} {times[3]:F3} {times[0]:F3} {times[6]:F3} {sizes[3]}"));
    }
}
