using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

// All three paths see the same sequence. Timing and allocation include consumption
// of the result. Each callback owns its state. Checks are independent of timing.
internal static class Measure
{
    internal static void Run(string name, int iterations, Func<int,long> plain,
        Func<int,long> auto, Func<int,long> hand, int fastRepeats=1)
    {
        if (iterations < 1) throw new ArgumentOutOfRangeException(nameof(iterations));
        Func<int,long>[] paths = [plain, auto, hand];
        string[] labels = ["plain","auto","hand"];
        int[][] order = [[0,1,2],[1,2,0],[2,0,1],[2,1,0],[1,0,2],[0,2,1],[0,1,2]];
        double[][] elapsed = [new double[7], new double[7], new double[7]];
        double[][] allocated = [new double[7], new double[7], new double[7]];
        long? expected = null;
        for (int round = -1; round < 7; round++)
        foreach (var path in order[Math.Max(0, round)])
        {
            var action = paths[path];
            // Repeat very short batches on the two faster arms. Check every result.
            int repeats = path==0 ? 1 : fastRepeats;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int pass=0; pass<repeats; ++pass)
            {
                long hash=0;
                for (int i = 0; i < iterations; i++)
                    hash = unchecked((hash * 1000003) ^ action(i));
                expected ??= hash;
                if (hash != expected.Value)
                    throw new InvalidOperationException($"{name}/{labels[path]} diverged in round {round}: {hash} vs {expected}");
            }
            long duration = Stopwatch.GetTimestamp() - start;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (round < 0) continue;
            elapsed[path][round] = duration * 1e9 / Stopwatch.Frequency / iterations / repeats;
            allocated[path][round] = (double)bytes / iterations / repeats;
        }
        for (int k=0; k<3; k++)
        {
            string times = string.Join(" ", elapsed[k].Select(t=>t.ToString("F2", CultureInfo.InvariantCulture)));
            double ns = elapsed[k].Order().ElementAt(3), bytes = allocated[k].Order().ElementAt(3);
            Console.WriteLine(FormattableString.Invariant($"RUN,{name},{labels[k]},{iterations*(k==0?1:fastRepeats)},{ns:F2},{bytes:F2},{expected},{times}"));
        }
    }
}
