using System.Diagnostics;
using System.Runtime.CompilerServices;

internal readonly record struct Sample(double Microseconds, long Bytes);

internal sealed class Measurements(bool verify)
{
    private const int Rounds = 7;
    private static int sink;
    private readonly List<string> failures = [];

    internal void Limit(bool passed, string message)
    {
        if (!passed) failures.Add(message);
    }

    internal int Finish()
    {
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        if (!verify) return 0;
        Console.WriteLine(failures.Count == 0 ? "# 検査合格" : $"# 検査失敗 {failures.Count} 件");
        return failures.Count == 0 ? 0 : 1;
    }

    // 結果を捨てる最適化を避け、計時中に文字列や配列を作らない。
    private static Sample Run(Func<int> operation, int iterations)
    {
        int sum = 0;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++) sum += operation();
        long ticks = Stopwatch.GetTimestamp() - start;
        Volatile.Write(ref sink, sum);
        return new(ticks * 1_000_000d / Stopwatch.Frequency / iterations,
            (GC.GetAllocatedBytesForCurrentThread() - allocated) / iterations);
    }

    private static int Warmup(Func<int> operation, int targetMicroseconds = 2_000)
    {
        for (int i = 0; i < 3; i++) operation();
        int n = 1;
        while (n < 16384 && Run(operation, n).Microseconds * n < targetMicroseconds) n *= 2;
        return n;
    }

    internal static void Measure(string name, int count, Func<int> operation, int targetMicroseconds = 2_000)
    {
        int iterations = Warmup(operation, targetMicroseconds);
        var results = new Sample[Rounds];
        for (int i = 0; i < Rounds; i++) results[i] = Run(operation, iterations);
        var time = results.Select(x => x.Microseconds).Order().ElementAt(Rounds / 2);
        var bytes = results.Select(x => x.Bytes).Order().ElementAt(Rounds / 2);
        Console.WriteLine($"{name}\t{count}\t{iterations}\t{time:F3}\t{bytes}");
    }

    internal void Pair(string scenario, string baseline, Func<int> first, long firstBudget,
        string candidate, Func<int> second, long secondBudget, double ratioLimit,
        Counters? calls = null, long? retained = null, int targetMicroseconds = 2_000)
    {
        string Observe(Func<int> operation, out int result)
        {
            calls?.Reset();
            result = operation();
            return calls?.ToString() ?? "-\t-\t-\t-";
        }

        string countsA = Observe(first, out int a);
        string countsB = Observe(second, out int b);
        if (a != b) throw new InvalidOperationException($"{scenario} の {baseline} と {candidate} の結果が異なります。");
        int n = Warmup(first, targetMicroseconds);
        int m = Warmup(second, targetMicroseconds);
        var left = new Sample[Rounds];
        var right = new Sample[Rounds];
        int SamplePairs(bool reverse)
        {
            int slow = 0;
            for (int i = 0; i < Rounds; i++)
            {
                // 順番による偏りを減らすため、標本ごとに実行順を入れ替える。
                bool baselineFirst = (i % 2 == 0) != reverse;
                if (baselineFirst) left[i] = Run(first, n);
                right[i] = Run(second, m);
                if (!baselineFirst) left[i] = Run(first, n);
                if (right[i].Microseconds > left[i].Microseconds * ratioLimit) slow++;
            }
            return slow;
        }

        int slow = SamplePairs(reverse: false);
        Print(scenario, baseline, left, left, firstBudget, countsA, retained, n);
        Print(scenario, candidate, right, left, secondBudget, countsB, retained, m);
        if (slow >= 5)
        {
            // 共有ランナーでの一時的な負荷と継続する退行を分ける。
            Console.WriteLine($"# {scenario} {candidate} が {slow}/{Rounds} 回上限を超えたため、反復数を 4 倍にして再計測");
            n *= 4;
            m *= 4;
            slow = SamplePairs(reverse: true);
            Console.WriteLine($"# {scenario} {candidate} 再計測時の上限超過 {slow}/{Rounds} 回");
        }
        Limit(slow < 5, $"{scenario} {candidate} が {baseline} の {ratioLimit} 倍を {slow}/{Rounds} 回超えました。");
    }

    internal void Print(string scenario, string operation, Sample[] samples, Sample[] baseline, long budget,
        string counts = "-\t-\t-\t-", long? retained = null, int iterations = 1)
    {
        int middle = samples.Length / 2;
        var times = samples.Select(x => x.Microseconds).Order().ToArray();
        long bytes = samples.Select(x => x.Bytes).Order().ElementAt(middle);
        double timeRatio = times[middle] / baseline.Select(x => x.Microseconds).Order().ElementAt(middle);
        double byteRatio = (double)bytes / baseline.Select(x => x.Bytes).Order().ElementAt(middle);
        Console.WriteLine($"{scenario}\t{operation}\t{iterations}\t{times[middle]:F3}\t{times[0]:F3}\t{times[^1]:F3}" +
            $"\t{timeRatio:F6}\t{bytes}\t{byteRatio:F6}\t{retained?.ToString() ?? "-"}\t{counts}");
        Limit(bytes <= budget, $"{scenario} {operation} の割当量が上限 {budget} B を超えました。実測 {bytes} B");
    }

    // 入力と定義を既に保持した状態から、結果を追加で保持する費用を概算する。
    internal static long Retained(Func<object> create)
    {
        long[] estimates = [LiveDelta(create), LiveDelta(create), LiveDelta(create)];
        Array.Sort(estimates);
        return estimates[1];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long LiveDelta(Func<object> create)
    {
        var roots = new object[8];
        long before = LiveBytes();
        for (int i = 0; i < roots.Length; i++) roots[i] = create();
        long after = LiveBytes();
        GC.KeepAlive(roots);
        return Math.Max(0, after - before) / roots.Length;
    }

    private static long LiveBytes()
    {
        // 前の標本の弱い参照とファイナライザーの処理を済ませてからヒープを調べる。
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        var info = GC.GetGCMemoryInfo();
        return info.HeapSizeBytes - info.FragmentedBytes;
    }
}
