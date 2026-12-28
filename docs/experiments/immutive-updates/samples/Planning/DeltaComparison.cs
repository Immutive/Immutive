using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Demo;

// Measure Submit with identical immutable inputs. Each scenario includes decoding a
// fresh draft. HTTP, JSON, request construction and initial plan validation are excluded.
internal static class DeltaComparison
{
    // Six orders, each repeated twice. Rotations alone favor a fixed successor
    // to the slower scan within each round.
    private const int Rounds = 12;
    private static readonly int[][] Orders =
        [[0, 1, 2], [1, 2, 0], [2, 0, 1], [0, 2, 1], [2, 1, 0], [1, 0, 2]];
    private static readonly ValidationMode[] Modes = [ValidationMode.Scan, ValidationMode.Delta, ValidationMode.Hand];

    public static void Run()
    {
        Console.WriteLine("jobs\tscenario\tmode\tns\tallocated_B\tretained_B\tvs_scan_B");
        CompareFold();
        foreach (int count in new[] { 3, 96 })
        {
            var plan = Plan.ForComparison(count);
            var a = new Request(1, [new(1, 1, "workers", "2")]);
            var b = new Request(1, [new(1, 1, "workers", "3")]);
            var multi = new Request(1, [new(1, 1, "workers", "2"), new(1, count, "workers", "2"),
                new(2, 1, "workers", "2")]);
            var over = new Request(1, [new(1, 1, "workers", "99")]);
            var close = new Request(1, [new(0, 0, "close", "10")]); // every job ends at 10
            var next = b with { Version = 2 };
            var warm = Modes.Select(mode => Open(plan, mode)).ToArray();
            var expected = Submit(warm[0], over, errors: count + 1).Errors;
            foreach (var store in warm)
            {
                Submit(store, a);
                if (!Submit(store, over, errors: count + 1).Errors.SequenceEqual(expected))
                    throw new InvalidOperationException("Different capacity error targets or messages");
            }

            Compare(count, "first", 1200, (m, _) => Submit(Open(plan, Modes[m]), a));
            Compare(count, "same", 1600, (m, i) => Submit(warm[m], (i & 1) == 0 ? a : b));
            Compare(count, "multi", 800, (m, _) => Submit(warm[m], multi));
            Compare(count, "over", 800, (m, _) => Submit(warm[m], over, errors: count + 1));
            Compare(count, "close", 800, (m, _) => Submit(warm[m], close));
            Compare(count, "first16", 100, (m, _) =>
            {
                var store = Open(plan, Modes[m]);
                for (int i = 0; i < 16; ++i) Submit(store, (i & 1) == 0 ? a : b);
            });
            Compare(count, "commit_next", 160, (m, _) =>
            {
                var store = Open(plan, Modes[m]);
                Submit(store, a);
                Submit(store, a, commit: true);
                Submit(store, next);
            });
            Retention(count, plan, a);
            GC.KeepAlive(warm);
        }
    }

    // Isolate the sparse loop, including binding the pending keys on every call.
    // Preparation, HTTP decoding, row factories and copying the array are excluded.
    private static void CompareFold()
    {
        var jobs = Plan.ForComparison(96).Teams[0].Jobs;
        var batch = new RowIndex<JobId, Job>(GridDraft.Identify).CreateBatch<JobChanges>();
        batch.SetWorkers(new JobId(96), 3);
        foreach (int targets in new[] { 1, 3 })
        {
            if (targets == 3)
            {
                batch.SetEnd(new JobId(32), 25);
                batch.SetWorkers(new JobId(1), 2);
            }
            const int n = 50_000;
            var times = new[] { new double[Rounds], new double[Rounds] };
            for (int round = -1; round < Rounds; ++round)
            for (int j = 0; j < 2; ++j)
            {
                int m = (round + j) & 1;
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < n; i++)
                {
                    bool ok = m == 0 ? PlanTotals.Fold(batch, jobs, 96, out var result)
                                      : PlanTotals.Hand(batch, jobs, 96, out result);
                    if (!ok || result.Workers != (targets == 1 ? 98 : 99) || result.LatestEnd != (targets == 1 ? 0 : 25))
                        throw new InvalidOperationException("Incorrect folded result.");
                }
                if (round < 0) continue;
                times[m][round] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
                if (GC.GetAllocatedBytesForCurrentThread() != before)
                    throw new InvalidOperationException("Prepared fold allocated.");
            }
            for (int m = 0; m < 2; ++m)
                Console.WriteLine(FormattableString.Invariant(
                    $"96\tfold{targets}\t{Modes[m + 1]}\t{Median(times[m]):F1}\t0\t\t"));
        }
    }

    private static PlanStore Open(Plan plan, ValidationMode mode) =>
        new(useIndex: true, initial: plan, validation: mode);

    private static Response Submit(PlanStore store, Request request, int errors = 0, bool commit = false)
    {
        var response = store.Submit(request, commit);
        if (response.Conflict || response.Ok != (errors == 0) || response.Errors.Count != errors ||
            (commit && response.Plan?.Version != request.Version + 1))
            throw new InvalidOperationException("Unexpected validation result");
        return response;
    }

    private static double Median(double[] values)
    {
        Array.Sort(values);
        return (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
    }

    private static void Compare(int count, string name, int n, Action<int, int> run)
    {
        var times = Modes.Select(_ => new double[Rounds]).ToArray();
        var bytes = Modes.Select(_ => new double[Rounds]).ToArray();
        for (int round = -1; round < Rounds; ++round)
        for (int j = 0; j < Modes.Length; ++j)
        {
            int m = Orders[(round + 1) % Orders.Length][j];
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; ++i) run(m, i);
            if (round < 0) continue; // warm up each mode on this scenario
            times[m][round] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
            bytes[m][round] = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)n;
        }
        for (int m = 0; m < Modes.Length; ++m)
            Console.WriteLine(FormattableString.Invariant(
                $"{count}\t{name}\t{Modes[m]}\t{Median(times[m]):F1}\t{Median(bytes[m]):F1}\t\t"));
    }

    // Count both eager and lazy state after one team is touched. The same valid
    // plan and the holding array already exist at the baseline for every mode.
    private static void Retention(int count, Plan plan, Request first)
    {
        var bytes = Modes.Select(_ => new double[Rounds]).ToArray();
        for (int round = 0; round < Rounds; ++round)
        for (int j = 0; j < Modes.Length; ++j)
        {
            int m = Orders[round % Orders.Length][j];
            bytes[m][round] = Retained(plan, first, Modes[m]);
        }
        double scan = Median(bytes[0]);
        for (int m = 0; m < Modes.Length; ++m)
        {
            double retained = Median(bytes[m]);
            Console.WriteLine(FormattableString.Invariant(
                $"{count}\tretention\t{Modes[m]}\t\t\t{retained:F1}\t{retained - scan:F1}"));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double Retained(Plan plan, Request first, ValidationMode mode)
    {
        var stores = new PlanStore[256];
        long before = GC.GetTotalMemory(true);
        Populate(stores, plan, first, mode);
        long after = GC.GetTotalMemory(true);
        GC.KeepAlive(stores);
        return (after - before) / (double)stores.Length;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Populate(PlanStore[] stores, Plan plan, Request first, ValidationMode mode)
    {
        for (int i = 0; i < stores.Length; ++i)
            Submit(stores[i] = Open(plan, mode), first);
    }
}
