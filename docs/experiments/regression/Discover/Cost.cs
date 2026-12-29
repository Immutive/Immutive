using System.Diagnostics;

internal static class Cost
{
    public static void Run()
    {
        var corpus = Corpus.Build(Corpus.Known);
        var suite = corpus.Select();
        Console.WriteLine("phase,round,iterations,ns,bytes");
        (string Name, int N, Func<int> Job)[] phases =
        [
            ("derive", 1, () => Emit.Source(Corpus.Build(Corpus.Known).Select()).Length),
            ("select", 128, () => corpus.Select().Cost),
            ("emit", 128, () => Emit.Source(suite).Length)
        ];
        foreach (var p in phases) p.Job();
        for (int round = 0; round < 6; round++)
        for (int i = 0; i < phases.Length; i++)
        {
            var (name, n, job) = phases[(i + round) % phases.Length];
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            int total = 0;
            for (int j = 0; j < n; j++) total += job();
            long ticks = Stopwatch.GetTimestamp() - start;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (total == 0) throw new InvalidOperationException();
            Console.WriteLine($"{name},{round},{n},{ticks * 1e9 / Stopwatch.Frequency / n:F3},{(double)bytes / n:F3}");
        }
    }
}
