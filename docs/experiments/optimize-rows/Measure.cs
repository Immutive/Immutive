using System.Diagnostics;

namespace Trial;

internal static class Measure
{
    public static void Main() => Workload.Run();

    internal static void Case(string name, int iterations, Func<int> work)
    {
        int expected = work();
        double[] micros = new double[7];
        long[] bytes = new long[7];
        for (int n = -1; n < micros.Length; n++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
                if (work() != expected) throw new InvalidOperationException(name);
            var elapsed = Stopwatch.GetElapsedTime(start);
            long size = GC.GetAllocatedBytesForCurrentThread() - before;
            if (n < 0) continue;
            micros[n] = elapsed.TotalMicroseconds / iterations;
            bytes[n] = size / iterations;
        }
        Array.Sort(micros);
        Array.Sort(bytes);
        Console.WriteLine(FormattableString.Invariant($"trial {name} {expected} {micros[3]:F3} {micros[0]:F3} {micros[^1]:F3} {bytes[3]}"));
    }
}
