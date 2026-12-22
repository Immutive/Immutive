using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.StructuralView;

internal static class CollectionDisplay
{
    public static void Verify()
    {
        var schema = Cart.StructureSchema;
        var model = new Cart([new(11, "A", 10m), new(22, "B", 20m)], new() { ["A"] = 3 });
        var original = schema.Read(model);
        var lines = Cart.StructureFields.Lines;
        var plain = new StructureStyle { Culture = CultureInfo.InvariantCulture };
        var customer = plain.WithMember(lines.Source, new()
        {
            DisplayKey = StructureDisplayKey.FromMember(lines.Source, lines.Product)
        }).WithMember(lines.Product, new() { Hidden = true })
            .WithMember(lines.Amount, new() { UseDefaultFormat = false, UseDefaultLabel = false });
        var first = original.ForDisplay(customer).Root!.Children.First().Children.First();
        Check(first.Name == "A" && first.GetSourcePath()[1].Key is 11);
        Check(first.Children.All(c => c.Name != "Product") &&
            first.Children.Any(c => c.Name == "Amount" && c.Text == "10"));
        Check(original.ForDisplay(plain).Values.Any(c => c.Name == "金額" && c.Text == "10.00"));

        var removed = original.Root.Children.First().Children.First().Path;
        var hideFirst = plain with { HiddenPaths = [removed] };
        foreach (var (key, name) in new[] { (StructureDisplayKey.SourceIndex, "1"),
            (StructureDisplayKey.DisplayIndex, "0"), (StructureDisplayKey.Identity, "22") })
        {
            var screen = original.ForDisplay(hideFirst.WithMember(lines.Source, new() { DisplayKey = key }));
            Check(screen.Root!.Children.First().Children.Single().Name == name);
        }
        var list = hideFirst.WithMember(lines.Source, new() { CollectionDisplay = StructureCollectionDisplay.List });
        Check(original.ForDisplay(list).Root!.Children.First().Children.Single().Name == "0");
        var entries = plain.WithMember(Cart.StructureFields.Stock.Source,
            new() { CollectionDisplay = StructureCollectionDisplay.Entries });
        var values = original.ForDisplay(entries).Root!.Children.Last().Children.Single().Children;
        Check(values.Count == 2 && values[0].Text == "A" && values[1].Text == "3");
        Check(original.ForDisplay(plain.WithType<decimal>(new() { Hidden = true })).Values.All(v => v.Name != "金額"));
        Check(original.RenderHtml(customer).Contains("A", StringComparison.Ordinal));
        UseCase.Verified(11);
    }

    private static void Check(bool valid, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!valid) throw new InvalidOperationException($"表示キーと書式の検証 {line}");
    }
}

[GenerateStructureSchema("cart")]
internal sealed record Cart(CartItem[] Lines, Dictionary<string, int> Stock);
internal sealed record CartItem([property: StructureSchemaKey] int Id, string Product,
    [property: Display(Name = "金額"), DisplayFormat(DataFormatString = "{0:F2}")] decimal Amount);
