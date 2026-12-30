using Immutive.StateMachines;
using System.Diagnostics;

namespace Trial;

internal static class Measurement
{
    public static void Run<S,I,E>(Definition<S,I,E> spec, StateMachine<S,I,Intent<E>> baseline,
        List<(S State,I Input)> pairs) where S:notnull where I:notnull where E:notnull
    {
        var cases = pairs.ToArray();
        int expectedCount = pairs.Count(pair => baseline.Step(pair.State, pair.Input).Accepted);
        foreach (var (label,machine) in new[]{ ("switch", baseline), ("spec", spec.Compile()) })
        {
            var times = new double[51];
            var bytes = new long[51];
            const int rounds = 4000;
            for (int k = -5; k < times.Length; k++)
            {
                int count = 0;
                long start = Stopwatch.GetTimestamp();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int n = 0; n < rounds; n++)
                    foreach (var pair in cases)
                        if (machine.Step(pair.State, pair.Input).Accepted) count++;
                long total = GC.GetAllocatedBytesForCurrentThread() - allocated;
                var elapsed = Stopwatch.GetElapsedTime(start);
                if (count != rounds * expectedCount) throw new Exception("Mismatch during measurement.");
                if (k < 0) continue;
                times[k] = elapsed.TotalNanoseconds / (cases.Length * rounds);
                bytes[k] = total;
            }
            Array.Sort(times);
            Array.Sort(bytes);
            Console.WriteLine(FormattableString.Invariant($"{typeof(S).Name} {label} p50={times[25]:F1} p95={times[48]:F1} ns/step; {bytes[25]} bytes/batch"));
        }
    }
}
