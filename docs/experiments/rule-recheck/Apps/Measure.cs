using System.Diagnostics;

namespace Trial;

internal static class Measure
{
    private static bool timing;

    public static void Main(string[] args)
    {
        timing = args is ["--measure"];
        Cases.Run();
        Console.WriteLine("Application operations passed");
    }

    internal static void Case(string name, int count, Func<int> operation)
    {
#if TRIAL_TRACE
        Immutive.Invariants.Window.Audit.Flush("setup");
#endif
        int result = operation();
        if (operation() != result) throw new InvalidOperationException(name);
        Console.WriteLine($"case {name} {result}");
#if TRIAL_TRACE
        Immutive.Invariants.Window.Audit.Flush(name);
#endif
        if (!timing) return;
        var micros = new double[7];
        var allocated = new long[7];
        for (int j = -1; j < micros.Length; j++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
                if (operation() != result) throw new InvalidOperationException(name);
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (j < 0) continue;
            allocated[j] = (GC.GetAllocatedBytesForCurrentThread() - before) / count;
            micros[j] = elapsed.TotalMicroseconds / count;
        }
        Array.Sort(micros);
        Array.Sort(allocated);
        Console.WriteLine(FormattableString.Invariant($"timing {name} {result} {count} {micros[3]:F3} {micros[0]:F3} {micros[6]:F3} {allocated[3]}"));
    }
}
