using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using CommunityToolkit.HighPerformance.Buffers;

namespace Interning;

internal sealed record Job(Func<int,object> Get, IDisposable? Resource = null) : IDisposable
{
    public void Dispose() => Resource?.Dispose();
}

internal sealed record Trial(int N, int Duplicates, int Length, int Threads, int Depth, int Arity, int Classes, int Reuse)
{
    int Unique => N / 100 * (100 - Duplicates);
    internal int Id(int i) => i % Unique;

    internal Job Start(string method, string prefix)
    {
        if (Depth > 0) return new(new Trees(method, Depth, Arity, Classes, Reuse).Make);
        if (method == "toolkit")
        {
            var pool = new StringPool();
            return new(id => pool.GetOrAdd(prefix + id.ToString(CultureInfo.InvariantCulture)));
        }
        if (method == "string") return new(id => string.Intern(prefix + id.ToString(CultureInfo.InvariantCulture)));
        return Settings.Make(method, Length);
    }

    internal int Validate(string method, object[] roots, string prefix)
    {
        if (Depth > 0) return Trees.Verify(roots, Unique, Depth, Arity, Classes, method != "raw");
        var distinct = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < roots.Length; ++i)
        {
            int id = Id(i);
            if (roots[i] is string s)
            {
                if (s != prefix + id.ToString(CultureInfo.InvariantCulture)) throw new Exception("String");
            }
            else
            {
                var v = (Option)roots[i];
                if (v.Id != id || v.Payload.Length != Length ||
                    v.Payload.AsSpan().ContainsAnyExcept((char)('A' + id % 26))) throw new Exception("State");
            }
            if (method is not ("raw" or "toolkit") && !ReferenceEquals(roots[i], roots[id]))
                throw new Exception($"Lost live representative {method} {id} at {i}");
            distinct.Add(roots[i]);
        }
        return distinct.Count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal string Run(string method, string mode, string prefix)
    {
        // Root slots are the same for all methods. Allocate them outside both intervals.
        var roots = new object[N];
        if (method == "implicit") InterningContext.DefaultWeak.Trim();
        long before = mode == "heap" ? GC.GetTotalMemory(true) : 0;
        long startBytes = GC.GetTotalAllocatedBytes(true);
        long waits = Monitor.LockContentionCount;
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        var start = Stopwatch.GetTimestamp();
        using var job = Start(method, prefix);
        if (Threads == 1)
        {
            for (int i = 0; i < N; i++) roots[i] = job.Get(Id(i));
        }
        else
        {
            using var barrier = new Barrier(Threads);
            var workers = new Thread[Threads];
            for (int k = 0; k < Threads; ++k)
            {
                int worker = k;
                workers[k] = new Thread(() =>
                {
                    barrier.SignalAndWait();
                    for (int i = worker; i < N; i += Threads) roots[i] = job.Get(Id(i));
                });
                workers[k].Start();
            }
            foreach (var t in workers) t.Join();
        }
        var elapsed = Stopwatch.GetElapsedTime(start);
        long bytes = GC.GetTotalAllocatedBytes(true) - startBytes;
        long blocked = Monitor.LockContentionCount - waits;
        int c0 = GC.CollectionCount(0)-g0, c1 = GC.CollectionCount(1)-g1, c2 = GC.CollectionCount(2)-g2;
        long heap = mode == "heap" ? GC.GetTotalMemory(true) - before : 0;
        int distinct = Validate(method, roots, prefix);
        GC.KeepAlive(job);
        GC.KeepAlive(roots);
        return mode == "heap" ? $"{distinct},{heap}" :
            $"{distinct},{elapsed.TotalNanoseconds / N:F2},{(double)bytes / N:F2},{c0},{c1},{c2},{blocked}";
    }
}

internal static class Program
{
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
#if COUNT_VISITS
        foreach (int depth in new[] {1,3,5,9})
        foreach (string method in new[] {"full-pre","strong","normalize"})
        foreach (int cache in new[] {0,100})
        {
            var tree = new Trees(method, depth, 2, 1, cache);
            var original = tree.Make(0);
            Deep.Hashes = Deep.Comparisons = Expression.Hashes = Expression.Comparisons = 0;
            if (!ReferenceEquals(original, tree.Make(0))) throw new Exception("Duplicate");
            Console.WriteLine($"{depth},{method},{cache},{Deep.Hashes+Expression.Hashes},{Deep.Comparisons+Expression.Comparisons}");
        }
#else
        var mode = args[0];
        if (mode == "podaga") { Probes.External(); return; }
        if (mode == "lifetime") { Probes.Lifetime(args[1], int.Parse(args[2])); return; }
        if (mode == "edits") { Edits.Run(); return; }
        var methods = args[1].Split(',');
        int Number(int i) => int.Parse(args[i]);
        var trial = new Trial(Number(2), Number(3), Number(4), Number(5), Number(6), Number(7), Number(8), Number(9));
        var warm = trial with { N = Math.Min(trial.N, 2000) };
        // One process per input. Never time two methods together. Static pools are separate cases.
        foreach (var method in methods)
            for (int i = 0; i < 2; ++i) warm.Run(method, "warm", $"warm{i}/");
        for (int i = 0; i < Number(10); ++i)
        {
            foreach (string method in methods)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var result = trial.Run(method, mode, $"SKU{i:D2}/");
                Console.WriteLine($"{method},{i},{result}");
            }
            Array.Reverse(methods);
        }
#endif
    }
}
