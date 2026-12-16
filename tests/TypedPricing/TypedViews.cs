using Immutive.StructuralView;

internal static class TypedViews
{
    internal static void Check()
    {
        var sales = Order.StructureSchema;
        var lines = Order.StructureFields.Lines;
        var pricing = Pricing.StructureSchema.WithFormat(Pricing.StructureFields.Total,
            (value, _) => $"税込{value:0}");
        var quote = sales.Extend(lines.Source, pricing, line => new Pricing(line), out var fields);
        var gross = fields.Get(Pricing.StructureFields.Total);
        var selected = quote.Select(lines.ByKey(1).Get(gross));
        var input = new Order([new(1, 2, 500m)]);
        var tree = selected.Read(input);
        Check(tree.ForDisplay(new()).Values.Single().Text == "税込1100");
        Check(tree.Values.Single().Value is 1100m);
        var other = sales.Extend(lines.Source, pricing, line => new Pricing(line with { Quantity = 0 }), out _);
        Reject(() => other.Select(lines.ByKey(1).Get(gross)));
        var extended = quote.Extend("note", b => b.Scalar("Note", _ => "税込"));
        Check(extended.Select(lines.ByKey(1).Get(gross)).Read(input).Values.Single().Value is 1100m);
        var single = lines.Source.Element;
        var direct = single.Extend(pricing, line => new Pricing(line), out var mapped);
        var free = single.Extend(pricing, line => new Pricing(line with { UnitPrice = 0m }), out _);
        var amountField = mapped.Get(Pricing.StructureFields.Total);
        Check(direct.Select(amountField).Read(input.Lines[0]).Values.Single().Value is 1100m);
        Reject(() => free.Select(amountField));
        Reject(() => sales.Select(lines.ByKey(1).Get(gross)));
        Reject(() => quote.Extend(lines.Source, pricing, line => new Pricing(line), out _));
        Reject(() => sales.Extend(lines.Source, pricing.Select(Pricing.StructureFields.Total),
            line => new Pricing(line), out _));
        Reject(() => fields.Get(StructureSchema.Define<Pricing>("pricing", b => b.Scalar("Total", x => x.Total))
            .GetField<decimal>("Total")));

        var invoice = Invoice.StructureSchema;
        var detail = Invoice.StructureFields.Detail;
        var calls = 0;
        var additional = invoice.Extend(detail.Source, Totals.StructureSchema,
            x => { calls++; return new Totals(new Pricing(x.Detail!)); }, out var totals);
        var amount = totals.Get(Totals.StructureFields.Prices.Total);
        var selection = additional.Select(detail.Get(amount));
        Check(selection.Read(new(null)).Values.Single().Status == StructureValueStatus.NullAncestor);
        Check(calls == 0);
        Check(additional.RestoreSelection(selection.SaveSelection()).Read(new(new(1, 3, 100m)))
            .Values.Single().Value is 330m);
        Check(calls == 1);

        static void Check(bool ok)
        {
            if (!ok) throw new InvalidOperationException("計算モデルの合成");
        }

        static void Reject(Action action)
        {
            try { action(); }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return; }
            throw new InvalidOperationException("異なる定義の混在");
        }
    }
}

[GenerateStructureSchema("invoice")]
internal sealed record Invoice(Line? Detail);
[GenerateStructureSchema("totals")]
internal sealed record Totals(Pricing Prices);
