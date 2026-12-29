using System.Diagnostics;

internal static class Measure
{
    public static void Run(Dictionary<string, Test[]> plans, int rounds)
    {
        Console.WriteLine("round,plan,cases,steps,iterations,ns,bytes");
        var order = plans.ToArray();
        for (int round = -1; round < rounds; round++)
        for (int i = 0; i < order.Length; i++)
        {
            var (name, tests) = order[(i + round + order.Length) % order.Length];
            int steps = tests.Sum(t => t.Inputs.Length);
            int count = Math.Max(1, 8192 / steps);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < count; j++)
                foreach (var test in tests) test.Run(Lane.Delayed);
            long ticks = Stopwatch.GetTimestamp() - start;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (round >= 0) Console.WriteLine($"{round},{name},{tests.Length},{steps},{count}," +
                $"{ticks * 1e9 / Stopwatch.Frequency / count:F2},{(double)bytes / count:F2}");
        }
    }
}
