using System.Diagnostics;

internal static class Measure
{
    static int sink;
    internal static void Run()
    {
        Console.WriteLine("lane,round,method,count,ns,bytes");
        foreach (var lane in new[] { Lane.Delayed, Lane.ForgetTicket })
        {
            var left = Study.Record(Lane.Sync);
            var right = Study.Record(lane);
            var compactLeft = left.Minimize();
            var compactRight = right.Minimize();
            int Value(Search<Input> result) => result.Pairs + (result.Difference?.Length ?? 0);
            (string Method, int Count, Func<int> Run)[] cases =
            [
                ("hand", 128, () => (Examples.Pass(Lane.Sync) & Examples.Pass(lane)) ? 1 : 0),
                ("enumerate", 1, () => (int)Enumeration.Run(lane, Study.Inputs, Study.Depth).Valid),
                ("record", 3, () => Study.Record(Lane.Sync).Table.Count + Study.Record(lane).Table.Count),
                ("minimize", 8, () => left.Minimize().Table.Count + right.Minimize().Table.Count),
                ("queryRaw", 64, () => Value(Comparison.Compare(left, right))),
                ("querySmall", 64, () => Value(Comparison.Compare(compactLeft, compactRight))),
                ("buildRaw", 3, () => Value(Comparison.Compare(Study.Record(Lane.Sync), Study.Record(lane)))),
                ("buildSmall", 3, () => Value(Comparison.Compare(Study.Record(Lane.Sync).Minimize(),
                    Study.Record(lane).Minimize())))
            ];
            foreach (var test in cases) sink ^= test.Run();
            for (int round = 0; round < 8; round++)
            for (int i = 0; i < cases.Length; i++)
            {
                var (method, count, run) = cases[(i + round) % cases.Length];
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int j = 0; j < count; j++) sink ^= run();
                long ticks = Stopwatch.GetTimestamp() - start;
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                double ns = ticks * 1e9 / Stopwatch.Frequency / count;
                Console.WriteLine($"{lane},{round},{method},{count},{ns:F2},{(double)bytes / count:F2}");
            }
        }
        GC.KeepAlive(sink);
    }
}
