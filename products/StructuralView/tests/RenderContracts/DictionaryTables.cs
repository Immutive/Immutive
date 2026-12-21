using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class DictionaryTables
{
    private sealed record Prices(Dictionary<string, int> Products);
    private sealed record Stock(Dictionary<string, Product> Products);
    private sealed record Product(int Price);

    private static readonly StructureStyle English = new()
    {
        Culture = CultureInfo.InvariantCulture,
        UICulture = CultureInfo.GetCultureInfo("en-US")
    };

    internal static void Check()
    {
        var prices = StructureSchema.From<Prices>("prices");
        var before = new Prices(new() { ["Tea"] = 100 });
        var after = new Prices(new() { ["Tea"] = 120 });
        var style = English.WithMember<Prices>("Products", new() { CollectionDisplay = StructureCollectionDisplay.Entries });
        var comparison = prices.Compare(before, after);
        var keys = prices.Select(prices.GetRepeat<int>("Products").AllKeys()).Read(after);
        foreach (var layout in new StructureLayout[]
        {
            new StructureLayout.Flat(StructureTableShape.Wide),
            new StructureLayout.Grouped(StructureTableShape.Wide) { Depth = 2 }
        })
        {
            var wide = style with { Layout = layout };
            Require(comparison.RenderMarkdown(wide).Contains("| 0 | Tea → Tea | 100 → 120 (Modified) |"));
            Require(comparison.Before.RenderMarkdown(wide).Contains("| 0 | Tea | 100 |"));
            Require(comparison.After.RenderHtml(wide).Contains("<th scope=\"row\">0</th><td>Tea</td><td>120</td>"));
            Require(comparison.ForDisplay(wide).RenderMarkdown() == comparison.RenderMarkdown(wide));
            Require(comparison.ForDisplay(wide).After.RenderHtml() == comparison.After.RenderHtml(wide));
            var keyOnly = keys.RenderMarkdown(wide);
            Require(keys.ForDisplay(wide).RenderMarkdown() == keyOnly);
            Require(keyOnly.Contains("| 0 | Tea |") && !keyOnly.Contains("120"));

            // キーと値の見出しが同じでも、元の位置と表示上の役割を使って列を分ける。
            // Use source location and display role to separate key and value columns with identical headings.
            var split = wide with
            {
                Layout = layout with { InlineValues = false, ComparisonOrder = StructureComparisonOrder.Before },
                Labels = new() { Key = "Field", Value = "Field" }
            };
            Require(comparison.RenderMarkdown(split).Contains("| 0 | Tea | Tea |  | 100 | 120 | Modified |"));
            Require(comparison.RenderHtml(split).Contains("<td>Tea</td><td>Tea</td><td></td><td>100</td><td>120</td><td>Modified</td>"));
        }

        var vertical = style with { Layout = new StructureLayout.Flat(StructureTableShape.Long) };
        var rows = comparison.RenderMarkdown(vertical);
        Require(rows.Contains("| 0 | Key | Tea | Tea |  |") && rows.Contains("| 0 | Value | 100 | 120 | Modified |"));
        Require(!rows.Contains("Group"));
        // 辞書を片側だけ展開しても、合成したキーと元の値は同じ要素の見出しを持つ。
        // Even when only one side expands the dictionary, the synthetic key and original value share an entry heading.
        foreach (var (paired, name) in new[]
        {
            (comparison.ForDisplay(style, English), "0 → Tea"),
            (comparison.ForDisplay(English, style), "Tea → 0")
        })
        foreach (var order in Enum.GetValues<StructureComparisonOrder>())
        foreach (var shape in new[] { StructureTableShape.Long, StructureTableShape.Wide })
        {
            var layout = new StructureLayout.Flat(shape) { ComparisonOrder = order };
            var report = paired.RenderMarkdown(layout);
            Require(report.Split("| " + name + " |").Length == (shape == StructureTableShape.Long ? 3 : 2));
            Require(report.Contains("100") && report.Contains("120") && !report.Contains("Value → Tea"));
            Require(paired.RenderHtml(layout).Contains(name));
        }
        CheckObjectValues();
    }

    private static void CheckObjectValues()
    {
        var schema = StructureSchema.From<Stock>("stock");
        var before = new Stock(new() { ["Coffee"] = new(200) });
        var after = new Stock(new() { ["Coffee"] = new(210) });
        var comparison = schema.Compare(before, after);
        var style = English.WithMember<Stock>("Products", new() { CollectionDisplay = StructureCollectionDisplay.Entries });
        var wide = style with { Layout = new StructureLayout.Flat(StructureTableShape.Wide) };
        Require(comparison.Before.RenderMarkdown(wide).Contains("| 0 | Coffee | 200 |"));
        Require(comparison.RenderMarkdown(wide).Contains("| 0 | Coffee → Coffee | 200 → 210 (Modified) |"));
        var vertical = style with { Layout = new StructureLayout.Grouped(StructureTableShape.Long) };
        var rows = comparison.RenderMarkdown(vertical);
        Require(rows.Contains("| 0 | Key | Coffee | Coffee |  |"));
        Require(rows.Contains("| 0 | Value / Price | 200 | 210 | Modified |"));
    }

    private static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
