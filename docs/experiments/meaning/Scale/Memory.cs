using System.Diagnostics;
using System.Runtime.CompilerServices;

internal readonly record struct Reading(string Name, long Bytes, long Created, long CreateNs, long UpdateBytes, long Ns, long Evaluated);
internal readonly record struct History(int Versions, long InputOnly, long Full, long Running, long Bins);
internal sealed record Report(long Input, Reading[] Variants, History[] Kept);

internal static class Memory
{
    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Unexpected memory experiment result");
    }

    public static Report Run()
    {
        const int size = 1_000_000;
        static Order Make() => new(Shared<Line>.Create(size, _ => new Line(100m, 2, 0)));
        var before = Make();
        var after = new Order(before.Lines.SetItem(123456, new Line(100m, 3, 0)));
        var expected = Pricing.Total(after);
        var input = Live(Make, 1);
        Console.WriteLine($"Managed input bytes including the Order root: {input:N0}");
        Console.WriteLine("Method                  live B      create B   create ms      edit B       ns/edit    projections");
        var rows = new List<Reading>();
        var full = Pricing.Capture(before);
        var run = Running.Capture(before);
        var bins = Bins.Capture(before);
        var changed = run.Update(after, out var work);
        Require(changed.Total == expected && work is { Projected: 2, Compared: 1, Rebuilt: false });
        var fresh = full.Update(after);
        Require(fresh.Stats.Projected == 1 && fresh.Total == expected);
        Measure("all rows", () => Pricing.Capture(before), () => full.Update(after).Total, fresh.Stats.Projected);
        foreach (int width in new[] { 32, 1024, 16384 })
        {
            var pages = Pages.Capture(before, width);
            int projections = pages.Update(after).Stats.Projected;
            Require(projections is > 0 && projections <= width);
            Measure($"pages {width}", () => Pages.Capture(before, width), () => pages.Update(after).Total, projections);
        }
        // Small results need replication to resolve GC noise. A changed line creates
        // a new 29-bin table sharing no table with the previous snapshot.
        Measure("29 scales", () => Bins.Capture(before), () => bins.Update(after).Total,
            bins.Update(after).Stats.Projected, () => bins.Update(after));
        Measure("total only", () => Running.Capture(before), () => run.Update(after).Total,
            work.Projected, () => run.Update(after));
        var all = Time(() => Pricing.Total(after), expected, 1);
        rows.Add(new("no cache", 0, 0, 0, all.Bytes, all.Ns, size));
        Print(rows[^1]);

        void Measure<T>(string name, Func<T> capture, Func<decimal> act, long terms, Func<T>? replicate = null)
        {
            _ = capture();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var once = capture();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            GC.KeepAlive(once);
            long retained = replicate == null ? Live(capture, 1) : Live(replicate, 512);
            var result = Time(act, expected, terms > 2000 ? 16 : terms > 100 ? 128 : 4096);
            long[] times = new long[5];
            for (int i = 0; i < times.Length; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var initial = capture();
                times[i] = (long)Stopwatch.GetElapsedTime(start).TotalNanoseconds;
                GC.KeepAlive(initial);
            }
            Array.Sort(times);
            rows.Add(new(name, retained, allocated, times[2], result.Bytes, result.Ns, terms));
            Print(rows[^1]);
        }
        static void Print(Reading x) => Console.WriteLine(
            $"{x.Name,-18} {x.Bytes,11} {x.Created,13} {x.CreateNs / 1e6,11:F2} {x.UpdateBytes,11} {x.Ns,13} {x.Evaluated,14}");

        // Isolate the cost of sharing from the arithmetic and the cost of
        // carrying the rest of a five-stage graph from its aggregate.
        var detached = new Order(Shared<Line>.Create(size, i => new(100m, i == 123456 ? 3 : 2, 0)));
        Require(run.Update(detached, out var scan).Total == expected &&
            scan is { Compared: size, Projected: 2, Rebuilt: false });
        var cold = Time(() => run.Update(detached).Total, expected, 1);
        Console.WriteLine($"No sharing: {scan.Compared} comparisons, {scan.Projected} projections, {cold.Ns} ns.");
        var input0 = new Invoice.Input(before, 1000m, 10m, 10000m);
        var input1 = input0 with { Lines = after };
        var invoice = Invoice.Capture(input0);
        long graph = Live(() => invoice.Update(input1), 512);
        var graphEdit = Time(() => invoice.Update(input1).Subtotal, expected, 4096);
        Console.WriteLine($"Invoice (incl. Running): {graph} live B, edit {graphEdit.Bytes} B, {graphEdit.Ns} ns.");

        // Hold just the initial version outside the measured roots. Each edit
        // refers to a different page, so the cost of retaining history is visible.
        var kept = new List<History>();
        foreach (int versions in new[] { 1, 100, 1000 })
        {
            long Test<T>(T seed, Func<T, Order, T> step)
            {
                return Live(() =>
                {
                    var history = new T[versions];
                    var prev = seed;
                    var input = before.Lines;
                    for (int i = 0; i < versions; i++)
                    {
                        input = input.SetItem(i * 997, new(100m, 3, i));
                        history[i] = prev = step(prev, new(input));
                    }
                    return history;
                }, versions == 1 ? 256 : 1);
            }
            var h = new History(versions, Test(before, static (_, next) => next),
                Test(full, static (prev, next) => prev.Update(next)),
                Test(run, static (prev, next) => prev.Update(next)),
                Test(bins, static (prev, next) => prev.Update(next)));
            Console.WriteLine(h);
            kept.Add(h);
        }

        var unsafePrice = new Order(before.Lines.SetItem(123456, new(100m, -1, 0)));
        var debit = run.Update(unsafePrice, out var debitWork);
        var signed = bins.Update(unsafePrice);
        Require(debit.Total == signed.Total && signed.Total == Pricing.Total(unsafePrice) &&
            debitWork.LinqRows == size && !signed.SequentialFallback && signed.Stats.Projected == 2);
        Console.WriteLine($"Return: total-only recheck={debitWork.Rebuilt}, LINQ={debitWork.LinqRows}, 29 scales={signed.Stats.Projected} projections.");
        return new(input, rows.ToArray(), kept.ToArray());
    }

    // Root arrays preallocated. Exclude the array header and reference slots.
    // Values stored inline contribute their stride; reference graphs are measured
    // after full collection. This estimates live managed bytes, not RSS.
    private static long Live<T>(Func<T> create, int copies)
    {
        Once(create, copies);
        long[] samples = [Once(create, copies), Once(create, copies), Once(create, copies)];
        Array.Sort(samples);
        return samples[1];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Once<T>(Func<T> create, int copies)
    {
        var roots = new T[copies];
        var old = GC.GetTotalMemory(true);
        for (int i = 0; i < roots.Length; i++) roots[i] = create();
        var bytes = GC.GetTotalMemory(true) - old;
        GC.KeepAlive(roots);
        GC.KeepAlive(create);
        return (long)Math.Round((double)bytes / copies) + (typeof(T).IsValueType ? Unsafe.SizeOf<T>() : 0);
    }

    private static (long Bytes, long Ns) Time(Func<decimal> act, decimal expected, int repetitions)
    {
        long[] costs = new long[7], times = new long[7];
        for (int sample = -1; sample < times.Length; sample++)
        {
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            decimal result = 0;
            for (int n = 0; n < repetitions; n++) result = act();
            var elapsed = Stopwatch.GetElapsedTime(start);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Require(result == expected);
            if (sample < 0) continue;
            costs[sample] = allocated / repetitions;
            times[sample] = (long)Math.Round(elapsed.TotalNanoseconds / repetitions);
        }
        Array.Sort(costs); Array.Sort(times);
        return (costs[3], times[3]);
    }
}
