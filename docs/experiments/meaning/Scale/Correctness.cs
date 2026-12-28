internal static class Correctness
{
    private sealed record State(Running Delta, Bins Scales, Pages Small, Pages Large);

    public static void Run()
    {
        int cases = 0, overflows = 0;
        static Order Prices(params decimal[] prices) =>
            new(Shared<Line>.Create(prices.Length, i => new Line(prices[i], 1, 0)));

        State? Check(Order order, State? prior = null)
        {
            cases++;
            decimal? expected;
            try { expected = Pricing.Total(order); }
            catch (OverflowException) { expected = null; overflows++; }

            T Match<T>(Func<T> compute, Func<T, decimal> total)
            {
                T snapshot;
                try { snapshot = compute(); }
                catch (OverflowException) when (expected == null) { return default!; }
                if (expected == null || !decimal.GetBits(total(snapshot)).SequenceEqual(decimal.GetBits(expected.Value)))
                    throw new InvalidOperationException($"{typeof(T).Name} disagrees with LINQ at case {cases}");
                return snapshot;
            }

            var delta = Match(() => prior?.Delta.Update(order) ?? Running.Capture(order), x => x.Total);
            var scales = Match(() => prior?.Scales.Update(order) ?? Bins.Capture(order), x => x.Total);
            var small = Match(() => prior?.Small.Update(order) ?? Pages.Capture(order, 32), x => x.Total);
            var large = Match(() => prior?.Large.Update(order) ?? Pages.Capture(order, 128), x => x.Total);
            return expected == null ? null : new State(delta, scales, small, large);
        }

        // Fresh captures and successive updates from unrelated roots. Never publish a failed edit.
        decimal[] values = [0m, new decimal(0, 0, 0, true, 2), 0.000m, 1m, -1m, 1.00m, -1.00m,
            0.1m, 0.5m, new decimal(1, 0, 0, false, 28), decimal.MaxValue, decimal.MinValue];
        var cursor = Check(Prices());
        foreach (decimal a in values)
        foreach (decimal b in values)
        foreach (decimal c in values)
        {
            var next = Prices(a, b, c);
            Check(next);
            cursor = Check(next, cursor) ?? cursor;
        }

        // Both orders of rounded additions, signed cancellation, and removal of
        // the last contributor to the maximum scale are included above.
        var rows = Shared<Line>.Create(259, i => new Line(i == 3 ? 1.000m : 1m, 2, 0));
        var basis = Check(new Order(rows));
        var reduced = rows.SetItem(3, new Line(1m, 2, 0));
        var changed = Check(new Order(reduced), basis);
        var memo = reduced.SetItem(3, reduced[3] with { Memo = 42 });
        var same = Check(new Order(memo), changed);
        var twice = memo.SetItem(4, new Line(1.2m, 3, 0)).SetItem(5, new Line(-2.5m, 1, 0));
        var edited = Check(new Order(twice), same);
        Check(new Order(twice.SetItem(258, new Line(3m, -2, 1))), edited);
        Check(new Order(Shared<Line>.Create(rows.Count, i => twice[i])), edited);
        Check(new Order(rows), edited);
        Check(Prices(), edited);

        // Projection overflow, then a new branch from the unchanged old snapshot.
        Check(new Order(rows.SetItem(3, new Line(decimal.MaxValue, 2, 0))), basis);
        Check(new Order(rows.SetItem(128, new Line(7.5m, 4, 0))), basis);
        Check(new Order(rows), basis);
        Console.WriteLine($"Running, Bins and Pages (32/128): {cases} cases matched LINQ including {overflows} overflows.");
    }
}
