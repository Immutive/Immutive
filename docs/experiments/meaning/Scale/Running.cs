// A reference to the current immutable input, its sum and one proof bit.
// The constructor is private so the fast path cannot start from an arbitrary sum.
internal readonly struct Running
{
    private readonly Shared<Line> source;
    public decimal Total { get; }
    public bool Certified { get; }

    private Running(Shared<Line> source, decimal total, bool certified)
        => (this.source, Total, Certified) = (source, total, certified);

    public static Running Capture(Order order) => Rebuild(order, out _);

    private static Running Rebuild(Order order, out int projected)
    {
        ArgumentNullException.ThrowIfNull(order.Lines, "source");
        var sum = default(MoneySum);
        projected = 0;
        foreach (var row in order.Lines)
        {
            var term = Pricing.Project(row);
            projected++;
            sum = MoneySum.Combine(sum, term);
            // Stop before processing any more selectors to keep exception order.
            if (!sum.Safe) return new(order.Lines, Pricing.Total(order), false);
        }
        return new(order.Lines, sum.Value, true);
    }

    public Running Update(Order order) => Update(order, out _);

    public Running Update(Order order, out Cost cost)
    {
        ArgumentNullException.ThrowIfNull(order.Lines, "source");
        var change = new Delta { Sum = Total };
        if (Certified && source.Count == order.Lines.Count)
        {
            Changes.Visit(source, order.Lines, ref change);
            if (!change.Recheck)
            {
                cost = new(change.Compared, change.Projected, false, 0);
                return new(order.Lines, change.Sum, true);
            }
        }
        var refreshed = Rebuild(order, out int terms);
        cost = new(change.Compared, change.Projected + terms, true, refreshed.Certified ? 0 : order.Lines.Count);
        return refreshed;
    }

    internal readonly record struct Cost(int Compared, long Projected, bool Rebuilt, int LinqRows);

    private struct Delta : IChanges
    {
        public decimal Sum;
        public bool Recheck;
        public int Compared; public long Projected;

        public void Compare(Line before, Line after)
        {
            if (Recheck) return;
            Compared++;
            if (Pricing.Equivalent(before, after)) return;
            try
            {
                var x = Pricing.Project(before);
                var y = Pricing.Project(after);
                Projected += 2;
                // Removing the last occurrence of the maximum scale can change
                // the representation even if the numeric value stays equal.
                if (!y.Safe || x.Value.Scale == Sum.Scale && y.Value.Scale < Sum.Scale)
                {
                    Recheck = true;
                    return;
                }
                // The original certificate bounds every nonnegative subset.
                // Removing x is exact; adding y has to earn a new certificate.
                var rest = decimal.Abs(Sum - x.Value);
                if (rest.Scale != Sum.Scale) { Recheck = true; return; }
                var next = MoneySum.Combine(MoneySum.Of(rest), y);
                if (!next.Safe) Recheck = true;
                else Sum = next.Value;
            }
            catch (ArithmeticException)
            {
                Recheck = true; // Replay in original order to recover the first failure.
            }
        }
    }
}
