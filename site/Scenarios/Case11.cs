// Input: Line ID | 明細 ID
// Try: The display uses a product name and Japanese labels. Trace the price back to its numeric line ID. | 商品名と日本語の項目名で表示し、単価から元の明細 ID をたどります。
using Immutive.StructuralView;

namespace Scenarios.Case11;

[GenerateStructureSchema("cart")]
internal sealed record Cart(Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, string Product, int Price);

public static class Example
{
    public static string Run(int input)
    {
        var tree = Cart.StructureSchema.Read(new Cart([new(input, "Tea", 25)]));
        var lines = Cart.StructureFields.Lines;
        var style = new StructureStyle { PathSeparator = "・" }
            .WithMember(lines.Source, new()
            {
                Label = _ => "明細",
                DisplayKey = StructureDisplayKey.FromMember(lines.Source, lines.Product)
            })
            .WithMember(lines.Price, new() { Label = _ => "単価" });

        // Follow the source path even if several lines display the same product name.
        // 別の明細と商品名が同じでも元の経路から特定できる。
        var price = tree.ForDisplay(style).Values.Single(node => node.Name == "単価");
        var path = price.GetSourcePath();
        if (price.DisplayPath != "明細・Tea・単価" || !Equals(path[1].Key, input) ||
            !tree.TryGetNode(path, out var source))
            throw new InvalidOperationException("The display lost the line key.");
        return $"{price.DisplayPath} → {path} = {source.Value}";
    }
}
