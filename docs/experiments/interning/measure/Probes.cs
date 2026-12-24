using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Interning;

internal static class Probes
{
    // A rejected comparator is a result. Run in a short-lived process and keep every result alive.
    internal static void External()
    {
        foreach (int n in new[] { 1, 10, 12, 13, 16, 32, 100 })
        {
            using var pool = new Podaga.Interning.WeakHash();
            var original = Enumerable.Range(0, n).Select(i => new Option(i, 0).Intern(pool)).ToArray();
            int lost = 0;
            for (int i=0; i<n; ++i)
                if (!ReferenceEquals(original[i], new Option(i, 0).Intern(pool))) lost++;
            GC.KeepAlive(original);
            Console.WriteLine($"{n},{lost}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Option?[] Populate(InterningContext context, int step)
    {
        var retained = new Option?[100_000];
        for (int i=0; i<retained.Length; ++i)
        {
            var x = Option.Create(context, i, 0);
            if (step > 0 && i % step == 0) retained[i] = x;
        }
        return retained;
    }

    internal static void Lifetime()
    {
        foreach (string policy in new[] { "strong", "weak", "implicit" })
        foreach (int step in new[] { 0, 10, 1 })
        {
            var c = policy switch
            {
                "strong" => InterningContext.CreateStrong(),
                "weak" => InterningContext.CreateWeak(),
                _ => InterningContext.DefaultWeak
            };
            One(c, policy, step);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void One(InterningContext c, string policy, int step)
    {
        GC.Collect();
        c.Trim();
        long baseline = GC.GetTotalMemory(true);
        var roots = Populate(c, step);
        long before = GC.GetTotalMemory(true) - baseline;
        var slots = c.Inspect<Option>();
        long start = Stopwatch.GetTimestamp();
        c.Trim();
        double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        long after = GC.GetTotalMemory(true) - baseline;
        var end = c.Inspect<Option>();
        for (int i=0; i<roots.Length; ++i)
            if (roots[i] != null && !ReferenceEquals(roots[i], Option.Create(c, i, 0))) throw new Exception("Trim");
        GC.KeepAlive(roots);
        if (end.Entries != (policy == "strong" ? roots.Length : roots.Count(x => x != null)))
            throw new Exception("Unexpected live set");
        Console.WriteLine($"{policy},{step},{slots.Entries},{end.Entries},{before},{after},{us:F2}");
    }
}
