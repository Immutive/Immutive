using System.Diagnostics;

namespace Demo;

internal static class CompactComparison
{
    private static readonly ValidationMode[] Modes =
        [ValidationMode.Derived, ValidationMode.Compact, ValidationMode.ParentHand];

    public static void Run()
    {
        Console.WriteLine("teams,scenario,mode,ns,allocated_B,retained_B");
        Compare(8);
        Compare(128);
    }

    private static void Compare(int teams)
    {
        var plan = Plan.ForParentComparison(teams);
        PlanStore Open(ValidationMode mode) => new(useIndex: true, initial: plan, validation: mode);
        static Request Close(string value, long version = 1) => new(version, [new(0, 0, "close", value)]);
        var first = Close("55");
        var worker = new Request(1, [new(1, 65, "workers", "2")]);
        var repair = new Request(1, [new(0, 0, "close", "40"), new(1, 3, "end", "40"),
            new(1, 65, "end", "40"), new(1, 96, "end", "40")]);
        var next = Close("39", 2);
        var warm = Modes.Select(Open).ToArray();
        bool large = teams == 128;
        int coldRuns = large ? 16 : 256;

        RequestCase("first55", coldRuns, 0, true, store => store.Submit(first, false));
        RequestCase("first_worker", coldRuns, 0, true, store => store.Submit(worker, false));
        RequestCase("worker_then55", coldRuns, 0, true, store =>
        {
            if (!store.Submit(worker, false).Ok) throw new InvalidOperationException("Unexpected worker rejection.");
            return store.Submit(first, false);
        });

        // Isolate cold validation on the same accepted input. No store creation,
        // text decoding, draft construction or response allocation in this case.
        var draft = GridDraft.Read(first.Changes);
        var errors = new List<Problem>();
        Measure("prepare", coldRuns, m =>
        {
            if (!new PlanTotals(plan, Modes[m]).TryValidate(plan, draft, errors) || errors.Count != 0)
                throw new InvalidOperationException($"Unexpected fallback or rejection in {Modes[m]}.");
        });

        Preview("warm55", large ? 800 : 3600, 0, first);
        Preview("warm40", large ? 600 : 1500, 3, Close("40"));
        Preview("warm25", large ? 16 : 256, teams * 3, Close("25"));
        Preview("warm9", large ? 2 : 16, teams * 96, Close("9"));
        Preview("repair40", large ? 500 : 1500, 0, repair);
        Preview("worker", large ? 700 : 1800, 0, worker);
        RequestCase("commit_next", large ? 2 : 24, 3, true, store =>
        {
            var saved = store.Submit(repair, true);
            if (!saved.Ok || saved.Conflict || saved.Errors.Count != 0 || saved.Plan is not { Version: 2, Close: 40 })
                throw new InvalidOperationException("Expected the corrected plan at version 2.");
            return store.Submit(next, false);
        });

        Retention("retention", first);
        Retention("retention_worker", worker);
        GC.KeepAlive(warm);

        // Keep the earlier scenarios independent of this local-only cache.
        warm = Modes.Select(Open).ToArray();
        Preview("worker_local", large ? 700 : 1800, 0, worker);
        // Same number of late jobs as warm25, but different end times within
        // one page force a read of source values below the second maximum.
        plan = Plan.ForParentComparison(teams, spread: true);
        warm = Modes.Select(Open).ToArray();
        Preview("spread25", large ? 16 : 256, teams * 3, Close("25"));

        // Include the row lookup table if the first input uses a job key.
        void Retention(string name, Request request)
        {
            var retained = ParentComparison.Sample(m =>
                (ParentComparison.Retained(() => Open(Modes[m]), request, large ? 16 : 128), 0d));
            for (int m = 0; m < Modes.Length; ++m)
                Console.WriteLine(FormattableString.Invariant($"{teams},{name},{Modes[m]},,,{retained[m].Value:F1}"));
        }

        void Preview(string name, int n, int late, Request request) =>
            RequestCase(name, n, late, false, store => store.Submit(request, false));

        void RequestCase(string name, int n, int late, bool cold, Func<PlanStore, Response> submit)
        {
            Response Check(PlanStore store)
            {
                var response = submit(store);
                if (response.Conflict || response.Ok != (late == 0) || response.Errors.Count != 2 * late)
                    throw new InvalidOperationException($"Unexpected result for {name}.");
                return response;
            }

            // Verify all affected cells, messages and their order before timing.
            PlanStore Store(int m) => cold ? Open(Modes[m]) : warm[m];
            var expected = Check(Open(ValidationMode.Scan)).Errors;
            for (int m = 0; m < Modes.Length; ++m)
                if (!Check(Store(m)).Errors.SequenceEqual(expected))
                    throw new InvalidOperationException($"Different diagnostics for {name} in {Modes[m]}.");
            Measure(name, n, m => Check(Store(m)));
        }

        void Measure(string name, int n, Action<int> run)
        {
            var samples = ParentComparison.Sample(m =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < n; ++i) run(m);
                return (Stopwatch.GetElapsedTime(start).TotalNanoseconds / n,
                    (GC.GetAllocatedBytesForCurrentThread() - before) / (double)n);
            });
            for (int m = 0; m < Modes.Length; ++m)
                Console.WriteLine(FormattableString.Invariant(
                    $"{teams},{name},{Modes[m]},{samples[m].Value:F1},{samples[m].Bytes:F1},"));
        }
    }
}
