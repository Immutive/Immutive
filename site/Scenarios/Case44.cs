// Input: New catalog price | カタログの新価格
// Try: Change one dictionary value. Inspect the HTML column headings and changed row with the key in the path or in a separate cell. | 辞書の価格を 1 件変えます。キーをパスに含めた表と独立した欄に出した表で HTML の列見出しと変更行を確認します。
using System.Globalization;
using System.Xml.Linq;
using Immutive.StructuralView;

namespace Scenarios.Case44;

[GenerateStructureSchema("catalog")]
internal sealed record Catalog(Dictionary<string, int> Prices);

public static class Example
{
    public static string Run(int input)
    {
        var before = new Catalog(new() { ["A&B"] = 100 });
        var after = new Catalog(new() { ["A&B"] = input });
        var comparison = Catalog.StructureSchema.Compare(before, after);
        var basic = new StructureStyle { UICulture = CultureInfo.InvariantCulture, DifferencesOnly = false };
        var entries = basic.WithMember(Catalog.StructureFields.Prices.Source,
            new StructureItemStyle { CollectionDisplay = StructureCollectionDisplay.Entries });

        string Inspect(StructureStyle style, StructureTableShape shape)
        {
            var html = comparison.ForDisplay(style).RenderHtml(new StructureLayout.Flat(shape) { InlineValues = false });
            var table = XElement.Parse(html);
            var headers = table.Element("thead")!.Descendants("th").ToArray();
            var row = table.Element("tbody")!.Elements("tr").Single(r => r.Value.Contains("Modified"));
            if (row.Elements().Count() != headers.Length)
                throw new InvalidOperationException("Header and row widths differ.");

            return string.Join(" | ", headers.Select(h => h.Value)) + "\n" +
                   string.Join(" | ", row.Elements().Select(cell => cell.Value));
        }

        return $"Path\n{Inspect(basic, StructureTableShape.Path)}\nEntries\n{Inspect(entries, StructureTableShape.Wide)}";
    }
}
