using Immutive.StructuralView;

[GenerateStructureSchema("estimate")]
internal sealed record Estimate(Charge[] Parts, Charge[] Labor);

internal sealed record Charge([property: StructureSchemaKey] int Id, int Quantity, decimal UnitPrice);

[GenerateStructureSchema("prices")]
internal sealed record Prices(decimal Subtotal, decimal Total);

internal static class BulkPricing
{
    internal static void Check()
    {
        var calls = 0;
        Prices Calculate(Charge charge)
        {
            calls++;
            var subtotal = charge.Quantity * charge.UnitPrice;
            return new(subtotal, subtotal * 1.1m);
        }

        var estimate = Estimate.StructureSchema.ExtendAll(
            Prices.StructureSchema, (Charge c) => Calculate(c), out var prices);
        var subtotal = prices.Get(Prices.StructureFields.Subtotal);
        var total = prices.Get(Prices.StructureFields.Total);
        var part = Estimate.StructureFields.Parts.ByKey(7);
        var labor = Estimate.StructureFields.Labor.ByKey(7);
        var selected = estimate.Select(part.Get(subtotal), part.Get(total), labor.Get(total));

        var before = new Estimate([new(7, 2, 100m), new(8, 1, 80m)], [new(7, 1, 500m)]);
        var after = new Estimate([new(8, 1, 80m), new(7, 3, 100m)], [new(7, 2, 500m)]);
        var comparison = estimate.RestoreSelection(selected.SaveSelection()).Compare(before, after);
        if (calls != 0) throw new Exception("選択時に計算しました。");
        var changes = comparison.Changes.ToArray();
        if (calls != 4 || changes.Length != 3
            || !changes.Any(c => c is { Before.Value: 200m, After.Value: 300m })
            || !changes.Any(c => c is { Before.Value: 220m, After.Value: 330m })
            || !changes.Any(c => c is { Before.Value: 550m, After.Value: 1100m }))
            throw new Exception("部品と作業の計算結果が一致しません。");
        Console.WriteLine("部品と作業の同じ ID を別々に計算し、変更 3 件、変換 4 回を確認しました。");

        var shared = Estimate.StructureFields.Parts.Source.Element;
        var byDefinition = Estimate.StructureSchema.ExtendShared(
            shared, Prices.StructureSchema, Calculate, out var sharedPrices);
        var gross = sharedPrices.Get(Prices.StructureFields.Total);
        var amounts = byDefinition.Select(part.Get(gross), labor.Get(gross));
        if (!amounts.Read(after).Values.Select(v => (decimal)v.Value!).SequenceEqual([330m, 1100m]))
            throw new Exception("定義を共有する部品と作業の税込額が一致しません。");
        UseCase.Verified(14);
    }
}
