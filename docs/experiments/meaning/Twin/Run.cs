// Compiled with each plan. The same original snapshot is the parent of all edits.
public static class Run
{
    private static readonly Order Order = new(Shared<Line>.Create(10, _ => new Line(1000m, 1, 0)));
    private static readonly Invoice.Snapshot Original = Invoice.Capture(
        new Invoice.Input(Lines: Order, Discount: 0m, Rate: 10m, Limit: 11000m));

    public static (decimal, bool, string, string) Edit(int units, decimal discount, decimal rate, decimal limit)
    {
        var order = units == 10 ? Order : new Order(Order.Lines.SetItem(0, new Line(1000m, units - 9, 0)));
        List<string> executed = [], changed = [];
        var snapshot = Original.Update(new Invoice.Input(Lines: order, Discount: discount, Rate: rate, Limit: limit),
            (node, ran, diff) => { if (ran) executed.Add(node); if (diff) changed.Add(node); });
#if CHECK_DIRECT
        var expected = Invoice.Quote(order, discount, rate, limit);
        if (!MoneySum.Identical(snapshot.Screen, expected.Screen) || snapshot.Desk != expected.Desk)
            throw new Exception("The direct C# call and generated code disagree.");
#endif
        return (snapshot.Screen, snapshot.Desk, string.Join(",", executed), string.Join(",", changed));
    }
}
