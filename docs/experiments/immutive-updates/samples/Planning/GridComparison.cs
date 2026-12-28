using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Demo;

// Time the actual request handler, including draft decoding and parent rules.
// HTTP, JSON and the input delay are measured separately in tests/grid_latency.py.
internal static class GridComparison
{
    private const int Rounds = 7;

    public static void Run()
    {
        Console.WriteLine($"PlanStore.Submit, two teams, {Rounds} rotating rounds, median ns and allocated B per scenario");
        foreach (int count in new[] { 3, 32, 96 })
        {
            var plan = Plan.ForComparison(count);
            var a = new Request(1, [new(1, 1, "workers", "2")]);
            var b = new Request(1, [new(1, 1, "workers", "3")]);
            var c = new Request(1, [new(1, count, "workers", "2")]);
            var after = b with { Version = 2 };
            var scan = new PlanStore(false, plan);
            var indexed = new PlanStore(true, plan);
            Submit(scan, a);
            Submit(indexed, a);

            // Cold includes allocating a store on a pre-existing valid plan. Each
            // Submit makes a fresh draft, also when a store is reused.
            Console.WriteLine($"Jobs per team: {count}");
            Compare("first", 2500, (use, _) => Submit(new PlanStore(use, plan), a));
            Compare("same cell", 2500, (use, i) => Submit(use ? indexed : scan, (i & 1) == 0 ? a : b));
            Compare("switch rows", 2500, (use, i) => Submit(use ? indexed : scan, (i & 1) == 0 ? a : c));
            Compare("16 previews", 180, (use, _) =>
            {
                var store = new PlanStore(use, plan);
                for (int i = 0; i < 16; ++i) Submit(store, (i & 1) == 0 ? a : b);
            });
            Compare("check+commit+next", 400, (use, _) =>
            {
                var store = new PlanStore(use, plan);
                Submit(store, a);
                Submit(store, a, commit: true);
                Submit(store, after);
            });
            Retention(plan, a);
        }
    }

    private static void Submit(PlanStore store, Request request, bool commit = false)
    {
        var response = store.Submit(request, commit);
        if (!response.Ok || response.Conflict || response.Errors.Count != 0 ||
            (commit && response.Plan?.Version != request.Version + 1))
            throw new InvalidOperationException("Unexpected validation result");
    }

    private static void Compare(string name, int n, Action<bool, int> run)
    {
        var times = new[] { new double[Rounds], new double[Rounds] };
        var bytes = new[] { new double[Rounds], new double[Rounds] };
        for (int round = -1; round < Rounds; round++)
        for (int j = 0; j < 2; j++)
        {
            int mode = (round + j) & 1;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) run(mode == 1, i);
            if (round < 0) continue; // warm up both variants
            times[mode][round] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
            bytes[mode][round] = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)n;
        }
        string Format(int mode) => $"{times[mode].Order().ElementAt(Rounds / 2),10:F1} ns " +
            $"{bytes[mode].Order().ElementAt(Rounds / 2),7:F0} B";
        Console.WriteLine($"{name,-18} scan {Format(0)}   index {Format(1)}");
    }

    private static void Retention(Plan plan, Request request)
    {
        // Same model and already allocated stores. Only the first team is touched.
        var stores = Enumerable.Range(0, 512).Select(_ => new PlanStore(true, plan)).ToArray();
        long before = GC.GetTotalMemory(true);
        Warm(stores, request);
        long after = GC.GetTotalMemory(true);
        GC.KeepAlive(stores);
        Console.WriteLine($"Estimated retained B/store after indexing one team: {(after - before) / (double)stores.Length:F1}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Warm(PlanStore[] stores, Request request)
    {
        foreach (var store in stores) Submit(store, request);
    }
}
