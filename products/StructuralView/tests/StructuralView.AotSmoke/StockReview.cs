using Immutive.StructuralView;
using System.Globalization;

namespace StockReview;

[Flags]
internal enum Service : byte { Standard = 1, Cold = 128 }

[StructureSchemaScalar]
internal sealed record Amount(decimal? Value);

[GenerateStructureSchema("inventory")]
internal sealed record Stock(int[,] Counts, Service Shipping, Amount Price,
    [property: StructureDisplay(Hidden = true)] string Memo);

internal static class CheckStock
{
    internal static void Run()
    {
        var fields = Stock.StructureFields;
        var stock = Stock.StructureSchema.WithVariant<Amount, decimal>(fields.Price,
            value => value.Value is decimal n ? (true, n) : (false, 0m))
            .WithVariantFormat<Amount, decimal>(fields.Price, (n, culture) => n.ToString("F2", culture),
                (_, _) => "pending")
            .WithFieldId(fields.Price, "unit-price");
        var original = new Stock(new[,] { { 1, 2 } }, Service.Standard | Service.Cold, new(null), "internal");
        var updated = original with { Counts = new[,] { { 1, 4 } }, Price = new(3m) };
        var selected = stock.Select(fields.Price, fields.Counts.Cells.ByCoordinate(0, 1));
        var flags = stock.Select(fields.Shipping.All());
        var cold = stock.Select(fields.Shipping.ByKey(Service.Cold));
        var changed = original with { Shipping = Service.Standard };
        if (stock.RestoreSelection(flags.SaveSelection()).Compare(original, changed).Changes.Single()
                is not { Kind: StructureChangeKind.Removed, Before.Value: Service.Cold } ||
            stock.RestoreSelectionParts(flags.ExportSelection()).Read(original).Values.Select(v => v.Value)
                .ToArray() is not [Service.Standard, Service.Cold])
            throw new InvalidOperationException("Unexpected shipping flag selection.");
        var parts = selected.ExportSelection();
        if (parts.Fields[0].FieldId != "unit-price" || stock.GetMissingTranslations(CultureInfo.InvariantCulture).Count != 0)
            throw new InvalidOperationException("Unexpected stock metadata.");
        var compare = stock.RestoreSelectionParts(parts).Compare(original, updated);
        var style = new StructureStyle { Culture = CultureInfo.InvariantCulture };
        if (compare.Changes.Count() != 2 || !compare.After.ForDisplay(style).Values.Any(v => v.Text == "3.00")
            || stock.RestoreSelection(cold.SaveSelection()).Read(original).Values.Single().Value is not Service.Cold
            || stock.RestoreSelectionParts(cold.ExportSelection()).Read(changed).Values.Single().Status != StructureValueStatus.Missing
            || stock.Read(original).ForDisplay(style).Values.Any(v => v.Text == "internal"))
            throw new InvalidOperationException("Unexpected generated stock comparison.");
    }
}
