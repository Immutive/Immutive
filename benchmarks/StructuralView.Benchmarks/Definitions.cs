using System.Globalization;
using Immutive.StructuralView;

namespace StockMeasurements;

[Flags]
internal enum Delivery { Tracked = 1, Cold = 2 }

[GenerateStructureSchema("stock")]
internal sealed record Stock(int[,] Quantities, Delivery Options, Part Product,
    [property: StructureDisplay(Hidden = true)] string Note);

internal sealed record Part(int Quantity, AssemblyPlan? Details);
internal sealed record AssemblyPlan(Part Component);
internal sealed record Amount(decimal? Value);
internal sealed record Quote(Amount Price);

internal static class Definitions
{
    internal static void Measure()
    {
        Console.WriteLine("# 定義を使い回し、各回で新しい比較を作成。時間は 7 標本の中央値");
        Console.WriteLine("method\tcount\titerations\tmedian_us\tB/op");
        var before = new Stock(new int[16, 16], Delivery.Tracked, new(1, new(new(5, null))), "internal");
        var other = (int[,])before.Quantities.Clone();
        other[7, 3] = 4;
        var after = new Stock(other, Delivery.Tracked | Delivery.Cold, new(1, new(new(3, null))), "internal");
        var fields = Stock.StructureFields;
        var generated = Stock.StructureSchema;
        var selected = generated.Select(fields.Quantities.Cells.ByCoordinate(7, 3),
            fields.Options.All(), fields.Product.Details.Component.Quantity);
        var reflected = StructureSchema.From<Stock>("stock").RestoreSelection(selected.SaveSelection());
        var fixedIds = generated.WithFieldId(fields.Options.Source, "options")
            .Select(fields.Quantities.Cells.ByCoordinate(7, 3), fields.Options.All(),
                fields.Product.Details.Component.Quantity);

        foreach (var (name, schema) in new[] { ("reflection", reflected), ("generated", selected), ("fixed", fixedIds) })
        {
            var old = schema.Read(before);
            var current = schema.Read(after);
            int Compare() => schema.Compare(before, after).Changes.Count();
            int Reuse() => schema.CompareTrees(old, current).Changes.Count();
            if (Compare() != 3 || Reuse() != 3) throw new InvalidOperationException("Expected three stock changes.");
            Measurements.Measure($"{name}/compare", 3, Compare);
            Measurements.Measure($"{name}/compare-trees", 3, Reuse);
        }

        var style = new StructureStyle { Culture = CultureInfo.InvariantCulture };
        var french = CultureInfo.GetCultureInfo("fr");
        int Translations() => generated.GetMissingTranslations(french).Count;
        if (Translations() != 0 || generated.Read(before).ForDisplay(style).Values.Any(v => v.Text == "internal"))
            throw new InvalidOperationException("Unexpected display defaults.");
        Measurements.Measure("check-translations", 1, Translations);

        var source = StructureSchema.From<Quote>("prices", r => r.For<Amount>().AsScalar());
        var price = source.GetField(q => q.Price);
        var variant = source.WithVariant<Amount, decimal>(price,
            a => a.Value is decimal n ? (true, n) : (false, 0m));
        var original = new Quote(new(null));
        var updated = new Quote(new(100m));
        foreach (var (name, schema) in new[] { ("scalar", source), ("variant", variant) })
        {
            var definition = schema.Select(price);
            int Compare() => definition.Compare(original, updated).Changes.Count();
            if (Compare() != 1 || definition.Read(updated).Values.Single().Value is not Amount { Value: 100m })
                throw new InvalidOperationException("Unexpected price change.");
            Measurements.Measure($"{name}/compare", 1, Compare);
        }
    }
}
