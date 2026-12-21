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
        var total = direct.Select(amountField);
        var line = input.Lines[0];
        var definition = direct.GetFields().Single(f => f.MemberId == "Total");
        var choice = direct.Select(direct.GetSelection(definition));
        foreach (var schema in new[] { total, choice, direct.RestoreSelection(total.SaveSelection()) })
        {
            Check(schema.Read(line).Values.Single().Value is 1100m);
            var diff = schema.Compare(line, line with { Quantity = 3 });
            var change = diff.Changes.Single();
            Check(diff.HasChanges && ReferenceEquals(diff.Changes.Single(), change));
            Check(direct.TryGetField(change, out var source) && source.Id == definition.Id);
            var displayed = diff.ForDisplay(new()).After.Values.Single();
            Check(displayed.Text == "税込1650");
            Check(schema.TryGetField(displayed, out var item) && item.Id == definition.Id);
            var same = schema.Compare(line, line with { });
            Check(!same.Changes.Any() && !same.HasChanges);
        }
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
        UseCase.Verified(16);
    }
}

[GenerateStructureSchema("invoice")]
internal sealed record Invoice(Line? Detail);
[GenerateStructureSchema("totals")]
internal sealed record Totals(Pricing Prices);
