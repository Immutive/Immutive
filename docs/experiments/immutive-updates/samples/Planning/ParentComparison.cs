using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Demo;

internal static class ParentComparison
{
    private static readonly int[][] Orders =
        [[0, 1, 2], [1, 2, 0], [2, 0, 1], [0, 2, 1], [2, 1, 0], [1, 0, 2]];

    public static void Run(bool derived = false)
    {
        ValidationMode[] modes = derived
            ? [ValidationMode.DerivedTree, ValidationMode.Derived, ValidationMode.ParentHand]
            : [ValidationMode.Delta, ValidationMode.Parent, ValidationMode.ParentHand];
        var plan = Plan.ForParentComparison();
        int jobs = plan.Teams[0].Jobs.Length;
        PlanStore Open(ValidationMode mode) => new(useIndex: true, initial: plan, validation: mode);
        static Request Close(string value, long version = 1) => new(version, [new(0, 0, "close", value)]);
        var first = Close("55");
        var repair = new Request(1, [new(0, 0, "close", "40"), new(1, 3, "end", "40"),
            new(1, 65, "end", "40"), new(1, 96, "end", "40")]);
        var next = Close("39", 2);
        var warm = modes.Select(Open).ToArray();
        string baseline = derived ? "vs_tree_B" : "vs_scan_B";
        Console.WriteLine($"jobs\tscenario\tmode\tns\tallocated_B\tretained_B\t{baseline}");
        if (!derived) SelectPositions(plan.Teams[0]);
        Compare("first55", 400, 0, true, store => store.Submit(first, false));
        Preview("warm55", 6000, 0, first);
        Preview("warm40", 3000, 3, Close("40"));
        Preview("warm25", 600, 24, Close("25"));
        Preview("warm9", 32, 768, Close("9"));
        Preview("repair40", 3000, 0, repair);
        if (derived)
            Preview("worker", 3000, 0, new Request(1, [new(1, 65, "workers", "2")]));
        Compare("commit_next", 64, 3, true, store =>
        {
            var saved = store.Submit(repair, true);
            if (!saved.Ok || saved.Conflict || saved.Errors.Count != 0 || saved.Plan is not { Version: 2, Close: 40 })
                throw new InvalidOperationException("Expected the corrected plan at version 2.");
            return store.Submit(next, false);
        });

        // Measure retained state separately, after a single parent preview on the shared plan.
        var retained = Sample(m => (Retained(() => Open(modes[m]), first), 0d));
        for (int m = 0; m < modes.Length; ++m)
            Console.WriteLine(FormattableString.Invariant(
                $"{jobs}\tretention\t{modes[m]}\t\t\t{retained[m].Value:F1}\t{retained[m].Value - retained[0].Value:F1}"));
        GC.KeepAlive(warm);

        void Preview(string name, int n, int late, Request request) =>
            Compare(name, n, late, false, store => store.Submit(request, false));

        void Compare(string name, int n, int late, bool cold, Func<PlanStore, Response> submit)
        {
            Response Check(PlanStore store)
            {
                var response = submit(store);
                // Each late job identifies its own End and the shared Close cell.
                if (response.Conflict || response.Ok != (late == 0) || response.Errors.Count != 2 * late)
                    throw new InvalidOperationException($"Wrong result for {name}.");
                return response;
            }

            // Compare complete ordered targets and messages before starting the clock.
            var expected = Check(Open(ValidationMode.Scan)).Errors;
            PlanStore Store(int mode) => cold ? Open(modes[mode]) : warm[mode];
            for (int m = 0; m < modes.Length; ++m)
                if (!Check(Store(m)).Errors.SequenceEqual(expected))
                    throw new InvalidOperationException($"Diagnostics differ for {name} in {modes[m]}.");
            var samples = Sample(m =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < n; ++i) Check(Store(m));
                return (Stopwatch.GetElapsedTime(start).TotalNanoseconds / n,
                    (GC.GetAllocatedBytesForCurrentThread() - before) / (double)n);
            });
            for (int m = 0; m < modes.Length; ++m)
                Console.WriteLine(FormattableString.Invariant(
                    $"{jobs}\t{name}\t{modes[m]}\t{samples[m].Value:F1}\t{samples[m].Bytes:F1}\t\t"));
        }
    }

    // Compare just the selection, including conversion to the same source-order
    // mask. The control here is a simple direct loop without any index.
    private static void SelectPositions(Team team)
    {
        var rows = team.Jobs;
        var generic = new UpperBoundIndex<Job, int>(rows, static job => job.Window.End);
        var hand = new HandEndIndex(rows);
        const int n = 600_000;
        foreach (int bound in new[] { 55, 40, 9 })
        {
            UInt128 expected = bound switch
            {
                55 => 0,
                40 => UInt128.One << 2 | UInt128.One << 64 | UInt128.One << 95,
                _ => (UInt128.One << 96) - 1
            };
            var samples = Sample(m =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < n; ++i)
                {
                    UInt128 mask = 0;
                    if (m == 0)
                    {
                        for (int j = 0; j < rows.Length; ++j)
                            if (rows[j].Window.End > bound) mask |= UInt128.One << j;
                    }
                    else mask = PlanTotals.AsMask(m == 1 ? generic.Above(rows, bound) : hand.Above(rows, bound), rows.Length);
                    if (mask != expected) throw new InvalidOperationException("Wrong candidate positions.");
                }
                double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
                if (GC.GetAllocatedBytesForCurrentThread() != before)
                    throw new InvalidOperationException("Prepared selection allocated.");
                return (ns, 0d);
            });
            for (int m = 0; m < Orders[0].Length; ++m)
            {
                string name = m switch { 0 => "Loop", 1 => "Parent", _ => "ParentHand" };
                Console.WriteLine(FormattableString.Invariant(
                    $"{rows.Length}\tselect{bound}\t{name}\t{samples[m].Value:F1}\t0\t\t"));
            }
        }
    }

    // One untimed warm-up per mode, then each of the six orders once.
    internal static (double Value, double Bytes)[] Sample(Func<int, (double Value, double Bytes)> measure)
    {
        var values = Orders[0].Select(_ => new double[Orders.Length]).ToArray();
        var bytes = Orders[0].Select(_ => new double[Orders.Length]).ToArray();
        for (int m = 0; m < Orders[0].Length; ++m) _ = measure(m);
        for (int r = 0; r < Orders.Length; ++r)
        foreach (int m in Orders[r])
            (values[m][r], bytes[m][r]) = measure(m);
        static double Median(double[] samples)
        {
            Array.Sort(samples);
            return (samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) / 2;
        }
        return Enumerable.Range(0, Orders[0].Length).Select(m => (Median(values[m]), Median(bytes[m]))).ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static double Retained(Func<PlanStore> open, Request first, int count = 128)
    {
        var stores = new PlanStore[count];
        long before = GC.GetTotalMemory(true);
        Populate(stores, open, first);
        long after = GC.GetTotalMemory(true);
        GC.KeepAlive(stores);
        return (after - before) / (double)stores.Length;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Populate(PlanStore[] stores, Func<PlanStore> open, Request first)
    {
        for (int i = 0; i < stores.Length; ++i)
        {
            stores[i] = open();
            if (!stores[i].Submit(first, false).Ok)
                throw new InvalidOperationException("Initial preview failed.");
        }
    }
}
