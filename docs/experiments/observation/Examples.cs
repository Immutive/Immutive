internal static class Examples
{
    public enum Stock { Fill, Empty, Sell }
    public static Plan<bool, int> Inventory(bool sell, bool receipt)
    {
        Stock[] allowed = sell ? [Stock.Fill, Stock.Empty, Stock.Sell] : [Stock.Fill, Stock.Empty];
        return Observation.Compile(Enumerable.Range(0, 9).ToArray(), allowed,
            n => n > 0,
            (n, action) => (action switch
            {
                Stock.Fill => 8,
                Stock.Empty => 0,
                Stock.Sell => Math.Max(0, n - 1),
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            }, receipt && action == Stock.Empty ? n : -1));
    }

    public static Plan<bool, bool> Dial(bool upOnly) =>
        Observation.Compile(new[] { 0, 1, 2, 3 }, new[] { 1, 2, 3 },
            i => upOnly ? i == 0 : i % 2 == 0, (i, turn) => ((i + turn) % 4, false));

    public static Window Seats() => new(3, w => w[0] && w[1] && w[2]);
    public static Window Signal() => new(3, w => w[0] && !w[1] && !w[2]);

    public static void Check()
    {
        var bulk = Inventory(false, false);
        var sell = Inventory(true, false);
        var receipt = Inventory(false, true);
        var axis = Dial(false);
        var up = Dial(true);
        Check(bulk.Table.Count == 2 && bulk.Distinguish(7, 8) is null);
        Check(sell.Table.Count == 9 && sell.Distinguish(7, 8) is [2, 2, 2, 2, 2, 2, 2]);
        Check(receipt.Table.Count == 9 && receipt.Distinguish(7, 8) is [1]);
        Check(axis.Table.Count == 2 && axis.Distinguish(1, 3) is null);
        Check(up.Table.Count == 4 && up.Distinguish(1, 3) is [0]);
        Check(axis.Table.Move(axis.Map[0], 1) is { Write: false, Redraw: false });
        Check(sell.Table.Move(sell.Map[2], 2) is { Write: true, Redraw: false });

        // The tempting display-only implementation replaces every positive count by 1.
        int representative = Array.FindIndex(sell.Map, i => sell.Table.View(i));
        Check(!sell.Table.View(sell.Table.Move(sell.Map[representative], 2).Next));
        Check(sell.Table.View(sell.Table.Move(sell.Map[2], 2).Next));
        Console.WriteLine("Display-only error: 2 -> sell one -> reports empty. Full model still has 1.");
        // Default decimal equality forgets scale. Observe scale explicitly if it is part of the display.
        static int Scale(bool expose) => Observation.Compile(new[] { false, true }, new[] { 0 },
            s => (amount: s ? 1.00m : 1m, scale: expose && s ? 2 : 0), (s, _) => (s, false)).Table.Count;
        Check(Scale(false) == 1 && Scale(true) == 2);
        Stats("stock/bulk", bulk);
        Stats("stock/+sell", sell);
        Stats("stock/bulk+receipt", receipt);
        Stats("dial/axis", axis);
        Stats("dial/up", up);

        static void Check(bool ok)
        {
            if (!ok) throw new InvalidOperationException("Unexpected example outcome.");
        }
        static void Stats<R>(string name, Plan<bool, R> plan)
        {
            var table = plan.Table;
            var edges = plan.Map.SelectMany(id => Enumerable.Range(0, table.Actions)
                .Select(a => table.Move(id, a))).ToArray();
            Console.WriteLine($"{name}: {plan.Map.Length} -> {table.Count} states, " +
                $"{edges.Count(e => e.Write)} writes, {edges.Count(e => e.Redraw)} redraws / {edges.Length} original edges");
        }
    }
}
