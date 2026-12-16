using Immutive.StructuralView;

internal static class StablePricing
{
    internal static void Check()
    {
        var parts = Estimate.StructureFields.Parts;
        var source = Estimate.StructureSchema.WithFieldId(parts.Source, "quoted-parts");
        var model = Prices.StructureSchema;
        var total = Prices.StructureFields.Total;
        static Prices Calculate(Charge c) => new(c.UnitPrice * c.Quantity, c.UnitPrice * c.Quantity * 1.1m);
        var quote = source.ExtendAll(model, (Charge c) => Calculate(c), out var added);
        var price = added.Get(total);
        var selected = quote.Select(parts.ByKey(7).Get(price));
        var partsToStore = selected.ExportSelection();
        var item = partsToStore.Fields.Single();
        if (item.Elements.Single().FieldId != "quoted-parts"
            || quote.RestoreSelectionParts(partsToStore).SaveSelection() != selected.SaveSelection()
            || quote.RestoreSelection(selected.SaveSelection()).Read(new([new(7, 1, 100m)], [])).Values.Single().Value is not 110m)
            throw new InvalidOperationException("計算した税込額の保存に元の固定 ID が使われていません。");

        var pinned = model.WithFieldId(total, "gross");
        try
        {
            _ = source.ExtendAll(pinned, (Charge c) => Calculate(c), out _);
            throw new InvalidOperationException("固定 ID を異なる配置に一括で割り当てました。");
        }
        catch (ArgumentException) { }
    }
}
