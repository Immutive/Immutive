using Immutive.StructuralView;

namespace OrderFlow;

[GenerateStructureSchema("offers")]
internal sealed record Offers(Dictionary<int, Offer> Products);
internal sealed record Offer(string Name, decimal Price);

internal static class NamedPrices
{
    private sealed record Catalog(Dictionary<int, (string Name, decimal Price)> Products);

    internal static void Check()
    {
        // CLR の Item1 / Item2 とソース上の名前を別々の項目として公開しない。
        // Expose each tuple field once, even though Item1 and Item2 also have source-level names.
        var product = StructureSchema.Define<(string Name, decimal Price)>("product", b =>
        {
            b.Scalar("Name", x => x.Name);
            b.Scalar("Price", x => x.Price);
        });
        var catalog = StructureSchema.Define<Catalog>("offers", b =>
            b.Dictionary<Dictionary<int, (string Name, decimal Price)>, int, (string Name, decimal Price)>(
                "Products", x => x.Products, product));
        var products = catalog.GetRepeat<(string Name, decimal Price)>("Products");
        var selection = catalog.Select(products.ByKey(7).Get(products.Element.GetField<decimal>("Price")));
        var saved = selection.SaveSelection();
        var before = new Catalog(new() { [7] = ("箱", 100m), [8] = ("袋", 10m) });
        var after = new Catalog(new() { [7] = ("箱", 80m), [8] = ("袋", 20m) });
        var change = catalog.RestoreSelection(saved).Compare(before, after).Changes.Single();

        var generated = Offers.StructureSchema.Select(Offers.StructureFields.Products.ByKey(7).Price);
        var read = Offers.StructureSchema.RestoreSelection(saved).Read(new(new() { [7] = new("箱", 80m) }));
        if (change.Before!.Value is not 100m || change.After!.Value is not 80m
            || saved != generated.SaveSelection() || read.Values.Single().Value is not 80m)
            throw new InvalidOperationException("辞書の値の単価を項目名と商品 ID で復元できません。");
    }
}
