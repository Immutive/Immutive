using System.Globalization;
using Immutive.StructuralView;

namespace Concepts;

[GenerateStructureSchema("order")]
internal sealed record Order(decimal Shipping, Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, int UnitPrice, int Quantity);

// The subtotal belongs to the quote, leaving the stored line unchanged.
// 小計は見積もり用の定義に追加し、保存する明細の型はそのまま使う。
[GenerateStructureSchema("pricing")]
internal sealed record Pricing(int Subtotal);

internal static class Tour
{
    public static object Build(string language)
    {
        var before = new Order(1200m, [new(7, 100, 1)]);
        var after = new Order(1500.50m, [new(7, 50, 2)]);
        var another = after with { Lines = [new(8, 20, 1), .. after.Lines] };
        var culture = CultureInfo.GetCultureInfo(language);
        var ja = language == "ja-JP";
        var fields = Order.StructureFields;
        var line = fields.Lines.ByKey(7);
        var schema = Order.StructureSchema;
        var quote = schema.Extend(fields.Lines.Source, Pricing.StructureSchema,
            item => new Pricing(item.UnitPrice * item.Quantity), out var pricing);
        var subtotal = line.Get(pricing.Get(Pricing.StructureFields.Subtotal));
        var style = new StructureStyle
        {
            UICulture = culture, Culture = culture, PathSeparator = ja ? "・" : " / ", DifferencesOnly = false
        }.WithMember(fields.Lines.Source, new() { Label = _ => ja ? "明細" : "Lines" })
         .WithMember(fields.Lines.UnitPrice, new() { Label = _ => ja ? "単価" : "Unit price" })
         .WithMember(Pricing.StructureFields.Subtotal, new() { Label = _ => ja ? "小計" : "Subtotal" });

        var reports = new List<object>();
        foreach (bool extended in new[] { false, true })
        foreach (bool shipping in new[] { false, true })
        {
            List<StructureSelection<Order>> chosen = [line.UnitPrice];
            if (extended) chosen.Add(subtotal);
            if (shipping) chosen.Add(fields.Shipping);
            var selected = (extended ? quote : schema).Select([.. chosen]);
            var comparison = selected.Compare(before, after);
            var extraLine = selected.Compare(before, another);
            var labels = style;
            if (extended)
            {
                // Name the calculation branch using the actual parent of the selected subtotal.
                // 選択した小計の実際の親を使って、計算の枝に表示名を付ける。
                var value = comparison.Before.Values.Single(v => v.Path.LastSegment?.MemberId == nameof(Pricing.Subtotal));
                labels = style.WithPath(value.Path.Parent!, new() { Label = _ => ja ? "計算" : "Pricing" });
            }

            // Line 8 must never leak into the selection. Both layouts use the same comparison.
            // 明細 8 は選択の対象外。表示を変えても元の比較を使う。
            foreach (bool hide in shipping ? new[] { false, true } : new[] { false })
            {
                var display = labels.WithMember(fields.Shipping, new()
                {
                    Label = _ => ja ? "送料" : "Shipping", Hidden = hide
                });
                var screen = comparison.ForDisplay(display);
                var flat = new StructureLayout.Flat();
                var tree = new StructureLayout.Tree();
                var html = screen.RenderHtml(flat);
                var other = extraLine.ForDisplay(display);
                if (screen.ChangeCount != (shipping ? 2 : 1) || screen.HiddenChangeCount != (hide ? 1 : 0) ||
                    screen.After.Values.Count() != 1 + (extended ? 1 : 0) + (shipping && !hide ? 1 : 0) ||
                    html != other.RenderHtml(flat) || screen.RenderHtml(tree) != other.RenderHtml(tree) ||
                    screen.RenderMarkdown(flat) != other.RenderMarkdown(flat) ||
                    screen.RenderJson(flat) != other.RenderJson(flat) || screen.RenderXml(flat) != other.RenderXml(flat) ||
                    screen.ChangeCount != other.ChangeCount || screen.HiddenChangeCount != other.HiddenChangeCount)
                    throw new InvalidOperationException("Check line 7, shipping visibility and the unrelated line.");

                reports.Add(new
                {
                    extended, shipping, hide, screen.ChangeCount, screen.HiddenChangeCount,
                    html, tree = screen.RenderHtml(tree), markdown = screen.RenderMarkdown(flat),
                    json = screen.RenderJson(flat), xml = screen.RenderXml(flat)
                });
            }
        }
        return new { before, after, extra = another.Lines[0], reports };
    }
}
