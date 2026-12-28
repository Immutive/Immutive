internal sealed record Step(string Node, bool Ran, bool Changed);
internal sealed record Example(string Edit, decimal Discount, decimal Rate, decimal Limit,
    decimal Subtotal, decimal Net, decimal Tax, decimal Screen, bool Desk, List<Step> Steps)
{
    public static Example[] Cases(bool gross)
    {
        var order = new Order(Shared<Line>.Create(10, _ => new(1000m, 1, 0)));
        var input = new Invoice.Input(order, Discount: 1000m, Rate: 10m, Limit: 10000m);
        var original = Invoice.Capture(input);
        Example Test(string label, Invoice.Input next)
        {
            List<Step> steps = [];
            var v = original.Update(next, (node, ran, changed) => steps.Add(new(node, ran, changed)));
            Verify(next, v, gross);
            Console.WriteLine($"{label,-10} Screen={v.Screen} Desk={v.Desk} ran={string.Join(",", steps.Where(x => x.Ran).Select(x => x.Node))}");
            return new(label, next.Discount, next.Rate, next.Limit, v.Subtotal, v.Net, v.Tax, v.Screen, v.Desk, steps);
        }
        var extra = new Order(order.Lines.SetItem(3, new(1000m, 2, 0)));
        Example[] result = [
            Test("same", input),
            Test("discount", input with { Discount = 2000m }),
            Test("rate", input with { Rate = 8m }),
            Test("limit", input with { Limit = 9500m }),
            Test("line", input with { Lines = extra }),
            Test("memo", input with { Lines = new(order.Lines.SetItem(3, new(1000m, 1, 1))) }),
            Test("cancel", input with { Lines = extra, Discount = 2000m })
        ];
        if (result[1].Steps.Single(s => s.Node == "Tax").Ran == gross ||
            result[2].Steps.Count(s => s.Ran) != 3 ||
            result[3].Steps.Single(s => s.Ran).Node != "Check" ||
            result[5].Steps.Single(s => s.Ran).Changed ||
            result[6].Steps.Single(s => s.Node == "Total").Ran != gross)
            throw new Exception("Wrong schedule");

        var prior = original;
        int count = 0;
        foreach (var n in new[] { 0, 1, 2, 7, 32, 33, 103 })
        foreach (var discount in new[] { 0m, 1m, 1000m, 20_000m })
        foreach (var rate in new[] { 0m, 8m, 10m, 12.5m })
        foreach (var limit in new[] { 0m, 10_000m, 50_000m })
        {
            var value = new Invoice.Input(new Order(Shared<Line>.Create(n, i => new(1000m, i % 3, 0))),
                discount, rate, limit);
            prior = prior.Update(value);
            Verify(value, prior, gross);
            count++;
        }
        Verify(input, original, gross);
        Console.WriteLine($"{count} transitions checked, tax on {(gross ? "subtotal" : "net")}.");
        return result;
    }

    private static void Verify(Invoice.Input x, Invoice.Snapshot v, bool gross)
    {
        var amount = Pricing.Total(x.Lines);
        decimal net = Math.Max(0m, amount - x.Discount);
        decimal tax = (gross ? amount : net) * x.Rate / 100m;
        if ((v.Subtotal, v.Net, v.Tax, v.Screen, v.Desk) != (amount, net, tax, net + tax, net + tax > x.Limit))
            throw new Exception("Graph and direct calculation differ");
    }
}
