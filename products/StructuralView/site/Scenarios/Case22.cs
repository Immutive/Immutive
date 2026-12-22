// Input: Recovered price | 回復後の価格
// Try: Change the new price. Products 7 and 8 both showed “Import failed”, but only 7 had an actual import error. | 回復後の価格を変えてください。商品 7 と 8 の表示は同じ「Import failed」でも、取込エラーだったのは 7 だけです。
using Immutive.StructuralView;
using Price = Immutive.StructuralView.StructureReportValue<decimal>;

namespace Scenarios.Case22;

[GenerateStructureSchema("prices")]
internal sealed record Catalog(Product[] Items);
internal sealed record Product([property: StructureSchemaKey] int Id, Price Price);

public static class Example
{
    public static string Run(int input)
    {
        const string label = "Import failed";
        // A pending price uses the default text and must stay outside the import failure list.
        // 入荷待ちの 9 番は既定の表示を使い、取込失敗の一覧に含めない。
        var pending = new Product(9, new Price.Unavailable("PENDING"));
        var before = new Catalog([new(7, new Price.Error("IMPORT")), new(8, new Price.Text(label)), pending]);
        var after = new Catalog([new(7, new Price.Value(input)), new(8, new Price.Value(100)), pending]);
        var style = new StructureStyle().WithTypeFormat<Price>((value, culture) => value switch
        {
            Price.Error { Code: "IMPORT" } => label,
            Price.Text text => text.Data,
            Price.Value amount => amount.Data.ToString(culture),
            _ => value.ToString()
        });
        var items = Catalog.StructureFields.Items;
        var matches = items.WhereDisplayValue(items.Price, style, text => text == label);
        var changes = Catalog.StructureSchema.Select(matches.Price).Compare(before, after).Changes.ToArray();

        // Use the stored states to tell an error from ordinary text with the same label.
        // 表示が同じエラーと代替文字は、元の値の種類で区別します。
        var recovered = changes.Single(c => c.Before?.Value is Price.Error { Code: "IMPORT" }
            && c.After?.Value is Price.Value);
        var id = recovered.Path[^2].Key;
        var price = ((Price.Value)recovered.After!.Value!).Data;
        if (changes.Length != 2 || id is not 7 || price != input)
            throw new InvalidOperationException("Only product 7 should recover from an import error.");

        return $"“{label}” → {changes.Length} matches\nRecovered → #{id}, price {price}";
    }
}
