using static Checks;

internal static class Checks
{
    public static void Require(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? message = null)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        Require(Pricing.SelectorMayThrow && Pricing.Reads == "Price, Quantity");
        Require(Balance.SelectorMayThrow && Balance.Reads == "Divisor, Price, Units");
        var o = new Basket(Shared<Offer>.Create(1000, _ => new(false, 10, 2)));
        var a = Offers.Capture(o);
        var b = a.Update(o with { Lines = o.Lines.SetItem(0, new(false, 25, 2)) });
        var c = b.Update(o with { Lines = o.Lines.SetItem(0, new(true, 25, 2)) });
        Require(b.Stats.Projected == 0 && b.Total == 0 && c.Total == 50);
        var empty = Offers.Capture(o with { Lines = Shared<Offer>.Create(0, _ => default) });
        Require(empty.Total == 0 && empty.Update(o).Stats.Projected == 1000);

        var one = new Trade(1, 1, 1, 0);
        var ledger = new Ledger(Shared<Trade>.Create(96, _ => one));
        var original = Balance.Capture(ledger);
        var memo = original.Update(ledger with { Entries = ledger.Entries.SetItem(1, one with { Note = 5 }) });
        Require(memo.Stats.Projected == 0 && memo.Total == 96);
        CheckErrors(new(long.MaxValue, 1, 1, 0), one, new(-1, 1, 1, 0));
        CheckErrors(new(long.MaxValue, 1, 1, 0), one, new(1, 1, 0, 0)); // overflow precedes division
        CheckErrors(new(1, 1, 0, 0), new(long.MaxValue, 1, 1, 0), one);
        CheckErrors(new(long.MinValue, 1, 1, 0), new(long.MaxValue, 1, 1, 0), new(long.MaxValue, 1, 1, 0));

        var rare = new Order(Shared<Line>.Create(3, i => new Line(i == 0 ? decimal.MaxValue : 0.1m, 1, 0)));
        var full = Pricing.Capture(rare);
        Require(full.SequentialFallback && MoneySum.Identical(full.Total, Pricing.Total(rare)));
        var fixedOrder = rare with { Lines = rare.Lines.SetItem(0, new(1.23456m, 1, 0)) };
        var again = full.Update(fixedOrder);
        Require(!again.SequentialFallback && again.Stats.Projected == 1 && again.Total == 1.43456m);
        var exact = new Order(Shared<Line>.Create(1, i => new Line(1m, 1, 0)));
        var exactBase = Pricing.Capture(exact);
        var scale = exactBase.Update(exact with { Lines = exact.Lines.SetItem(0, new(1.00m, 1, 0)) });
        Require(scale.Total == 1m && scale.Total.Scale == 2 && scale.Changed);
        var totals = new Totals(exactBase);
        var observer = new Log();
        var subscription = totals.Subscribe(observer);
        var broken = exact with { Lines = exact.Lines.SetItem(0, new(decimal.MaxValue, 2, 0)) };
        Require(Error(() => totals.Publish(broken)) == typeof(OverflowException));
        Require(ReferenceEquals(totals.Current, exactBase) && observer.Values.Count == 0);
        totals.Publish(fixedOrder);
        subscription.Dispose();
        totals.Publish(exact);
        Require(observer.Values.SequenceEqual([1.43456m]));

        // Multiversion branches, intervening edits, reverts and unrelated copies.
        var rng = new Random(291);
        var history = new List<(Order Order, Pricing.Snapshot Cached)> { (exact, exactBase) };
        for (int round = 0; round < 3000; round++)
        {
            var parent = history[rng.Next(history.Count)];
            var lines = round % 17 == 0
                ? Shared<Line>.Create(rng.Next(1, 512), i => new(i, 1, 0)) : parent.Order.Lines;
            int edits = rng.Next(6);
            for (int i = 0; i < edits; i++)
                lines = lines.SetItem(rng.Next(lines.Count), new Line(rng.Next(-1, 1000) / 100m, rng.Next(5), round));
            var next = new Order(lines);
            var from = history[rng.Next(history.Count)].Cached;
            var updated = from.Update(next);
            Require(MoneySum.Identical(updated.Total, Pricing.Total(next)));
            Require(MoneySum.Identical(parent.Cached.Total, Pricing.Total(parent.Order)));
            Require(updated.Changed == !updated.SameTotal(from));
            history.Add((next, updated));
        }
        Parallel.For(0, 128, i =>
        {
            var branch = ledger with { Entries = ledger.Entries.SetItem(i % ledger.Entries.Count, one with { Price = i }) };
            Require(original.Update(branch).Total == Balance.Total(branch));
        });
        Console.WriteLine("OK: hidden branch, helpers, scale, exception priority, unsubscribe, 3000 version pairs and 128 forks.");
    }

    private static Type? Error(Action action)
    {
        try { action(); return null; }
        catch (ArithmeticException failure) { return failure.GetType(); }
    }

    private static void CheckErrors(params Trade[] rows)
    {
        var book = new Ledger(Shared<Trade>.Create(rows.Length, i => rows[i]));
        var direct = Error(() => Balance.Total(book));
        Require(Error(() => Balance.Capture(book)) == direct);
        if (direct == null) Require(Balance.Capture(book).Total == Balance.Total(book));
    }
}

internal sealed record Trace(string Name, int Compared, int Skipped, int Projected, int Combined,
    int Replayed, int Nodes, decimal[] Notifications, decimal Total, bool Pending, int Hits);

internal static class Demo
{
    public static Trace[] Run(Order order, Pricing.Snapshot initial)
    {
        var lines = order.Lines;
        var add = lines.SetItem(123456, new(100m, 3, 0));
        var swap = add.SetItem(876543, new(100m, 1, 0));
        var many = lines;
        for (int i = 0; i < 100; i++) many = many.SetItem(i * 9999, new(100m, 3, 0));

        Trace Replay(string name, params Shared<Line>[] versions)
        {
            var feed = new Totals(initial);
            var log = new Log();
            using var sub = feed.Subscribe(log);
            var gate = Review.Capture(new Decision(checked((int)initial.Total), 200_000_050, false));
            var accepted = gate.Approve(Review.Node.Required);
            int probes = 0, skipped = 0, terms = 0, additions = 0, replayed = 0, nodes = 0, hits = 0;
            foreach (var version in versions)
            {
                var next = new Order(version);
                var v = feed.Publish(next);
                var stats = v.Stats;
                Require(MoneySum.Identical(v.Total, Pricing.Total(next)));
                probes += stats.Compared;
                skipped += stats.Skipped;
                terms += stats.Projected;
                additions += stats.Combined;
                nodes += stats.Nodes;
                if (v.SequentialFallback) replayed += version.Count;
                gate = gate.Update(new Decision(checked((int)v.Total), 200_000_050, false));
                if (accepted.Pending(gate) != 0) hits++;
            }
            var result = new Trace(name, probes, skipped, terms, additions, replayed, nodes, log.Values.ToArray(),
                feed.Current.Total, accepted.Pending(gate) != 0, hits);
            Console.WriteLine($"{name,-10} cmp={probes,7} skip={skipped,7} project={terms,4} add={additions,5} LINQ={replayed,7} nodes={nodes,6} events=[{string.Join(", ", log.Values)}] pending={result.Pending}");
            return result;
        }
        Trace[] rows = [
            Replay("one", add),
            Replay("memo", lines.SetItem(123456, new(100m, 2, 9))),
            Replay("cancel", swap),
            Replay("separate", add, swap),
            Replay("hundred", many),
            Replay("copy", Shared<Line>.Create(lines.Count, i => new(100m, i == 123456 ? 3 : 2, 0))),
            Replay("negative", lines.SetItem(123456, new(100m, -1, 0))),
            Replay("same", lines)
        ];
        Require(rows[0] is { Projected: 1, Compared: 1, Pending: true, Total: 200000100, Skipped: 999999 });
        Require(rows[1] is { Projected: 0, Combined: 0, Pending: false, Notifications.Length: 0 });
        Require(rows[2] is { Projected: 2, Notifications.Length: 0, Pending: false });
        Require(rows[3] is { Projected: 2, Notifications: [200000100, 200000000], Pending: false, Hits: 1 });
        Require(rows[4].Projected == 100 && rows[5] is { Compared: 1000000, Projected: 1 });
        Require(rows[6].Replayed == 1000000 && rows[7] is { Compared: 0, Projected: 0 });
        return rows;
    }
}
