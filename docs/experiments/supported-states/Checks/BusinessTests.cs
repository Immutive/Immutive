using static System.Numerics.BitOperations;

namespace Supported;

internal static class BusinessTests
{
    public static void Run()
    {
        CheckGrid();
        var full = Device.Decide(new(8), new(8, true));
        if (full != (new Device.Station(0), new Device.Dispense(8), null)
            || Device.Decide(full.Next, new(1, true)).Error != "invalid quantity")
            throw new InvalidOperationException("Stock boundary");
        CheckStream();
        CheckReports();
    }

    private static void CheckGrid()
    {
        var initial = Fixtures.Edit.Initial;
        for (int row = 0; row < 2; row++)
        for (int q = -1; q <= 101; q++)
        {
            var actual = Edit.Decide(initial, new(4, row, q));
            // The unchanged line plus the reserve leaves room for four or five units.
            string? error = q is < 0 or > 100 ? "invalid cell"
                          : q > (row == 0 ? 4 : 5) ? "order limit" : null;
            var first = new Edit.Line(row == 0 ? q : 2, 10);
            var second = new Edit.Line(row == 1 ? q : 1, 5);
            var order = new Edit.Order(5, 50, new(5, first, second));
            var expected = error is null ? (order, new Edit.SaveOrder(4, order), error)
                                         : (initial, default(Edit.SaveOrder), error);
            if (actual != expected)
                throw new InvalidOperationException($"Unexpected edit at row {row}, quantity {q}");
        }
        var last = initial with { Revision = int.MaxValue };
        if (Edit.Decide(last, new(int.MaxValue, 0, 2)).Error != "revision exhausted")
            throw new InvalidOperationException("Revision overflow");
    }

    private static void CheckStream()
    {
        const int count = 1_000_002;
        var totals = new Import.Totals();
        for (int i = 0; i < count; i += 3)
        {
            var result = Import.Decide(totals, new(i, i, i + 1, i + 2));
            if (result.Error != null || result.Effect != new Import.Append(i, 3 * i + 3))
                throw new InvalidOperationException($"Unexpected append at {i}");
            totals = result.Next;
        }
        if (totals != new Import.Totals(count, (long)count * (count - 1) / 2))
            throw new InvalidOperationException("Stream aggregate");
        if (Import.Decide(new(int.MaxValue, 0), new(int.MaxValue, 1, 2, 3)).Error != "aggregate overflow"
            || Import.Decide(new(0, long.MaxValue), new(0, 1, 2, 3)).Error != "aggregate overflow")
            throw new InvalidOperationException("Aggregate overflow");
    }

    private static void CheckReports()
    {
        // Enumerate actual rows as bit masks, independently of the overlap formula.
        var overlaps = new Dictionary<(int Population, int Paid, int Shipped), HashSet<int>>();
        for (int n = 0; n <= 7; n++)
        for (uint x = 0; x < (1u << n); x++)
        for (uint y = 0; y < (1u << n); y++)
        {
            var key = (n, PopCount(x), PopCount(y));
            if (!overlaps.TryGetValue(key, out var counts))
                overlaps[key] = counts = [];
            counts.Add(PopCount(x & y));
        }
        foreach (var ((n, paid, shipped), counts) in overlaps)
        {
            var actual = Report.Decide(new(1), new(new(2, n, paid), new(2, n, shipped)));
            if (counts.Count == 1
                ? actual != (new Report.Catalog(2), new Report.Publish(2, counts.Single()), null)
                : actual != (new Report.Catalog(1), default(Report.Publish), "need source rows"))
                throw new InvalidOperationException($"Population {n}, paid {paid}, shipped {shipped}");
        }
        var all = new Report.Summary(1, int.MaxValue, int.MaxValue);
        if (overlaps.Count != 204 || Report.Decide(default, new(all, all)).Effect.PaidAndShipped != int.MaxValue)
            throw new InvalidOperationException("Report coverage or arithmetic");
    }
}
