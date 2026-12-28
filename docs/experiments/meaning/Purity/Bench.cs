using System.Diagnostics;
using static Checks;

internal static class Bench
{
    // Each update forks from the same immutable order. The baseline also sees
    // the same Shared<T>, so neither side pays for cloning a million rows.
    public static void Run(Order order, Pricing.Snapshot initial)
    {
        const int index = 123456;
        var x = order.Lines[index];
        var y = x with { Quantity = 3 };
        var one = order with { Lines = order.Lines.SetItem(index, y) };
        var note = order with { Lines = order.Lines.SetItem(index, x with { Memo = 9 }) };
        var copy = new Order(Shared<Line>.Create(order.Lines.Count, i => i == index ? y : x));
        var negative = order with { Lines = order.Lines.SetItem(index, x with { Quantity = -1 }) };
        var full = Pricing.Total(one);
        Console.WriteLine($"Median of 7 samples, .NET {Environment.Version}, CPU count {Environment.ProcessorCount}. ns/op and allocated B/op.");
        Measure("build Shared", 1, () => Shared<Line>.Create(order.Lines.Count, _ => x).Count, order.Lines.Count);
        Measure("LINQ on Shared", 1, () => Pricing.Total(one), full);
        Measure("capture new tree", 1, () => Pricing.Capture(one).Total, full);
        Measure("updated copy without sharing", 1, () => initial.Update(copy).Total, full);
        Measure("negative: LINQ fallback", 1, () => initial.Update(negative).Total, Pricing.Total(negative));
        Measure("no change", 100000, () => initial.Update(order).Total, initial.Total);
        Measure("ignored field", 20000, () => initial.Update(note).Total, initial.Total);
        Measure("one changed row", 5000, () => initial.Update(one).Total, full);
        Measure("SetItem + Update", 5000, () => initial.Update(new(order.Lines.SetItem(index, y))).Total, full);
        // Optimistic floor for these exact data, requiring external knowledge of the
        // index and the formula. Not equivalent for general decimal inputs.
        Measure("manual, known index", 100000, () =>
        {
            var old = order.Lines[index];
            var edited = one.Lines[index];
            return initial.Total - old.Price * old.Quantity + edited.Price * edited.Quantity;
        }, full);
    }

    private static void Measure(string name, int count, Func<decimal> run, decimal expected)
    {
        Require(run() == expected);
        if (count > 1) for (int i = 0; i < count; i++) run();
        double[] ns = new double[7], bytes = new double[7];
        for (int i = 0; i < 7; i++)
        {
            if (count == 1) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            decimal last = 0;
            for (int j = 0; j < count; j++) last = run();
            ns[i] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
            bytes[i] = (GC.GetAllocatedBytesForCurrentThread() - startBytes) / (double)count;
            Require(last == expected);
        }
        Array.Sort(ns); Array.Sort(bytes);
        Console.WriteLine($"{name,-30} {ns[3],12:F0} ns {bytes[3],12:F0} B");
    }
}
