using System.Globalization;
using Immutive.StructuralView;
using OrderExample;

internal static class TreeTables
{
    internal static void Check()
    {
        var all = Order.StructureFields.Lines.All();
        var schema = Order.StructureSchema.Select(all.UnitPrice, all.Quantity, all.Subtotal);
        var result = schema.Compare(OrderCase.Before(), OrderCase.After());
        var changes = result.Changes.ToArray();
        var ja = CultureInfo.GetCultureInfo("ja-JP");
        var style = new StructureStyle { UICulture = ja, Culture = ja, PathSeparator = "・", DifferencesOnly = false }
            .WithMember<Line>("UnitPrice", new() { Order = 1 })
            .WithMember<Line>("Quantity", new() { Order = 2, Label = _ => "数量" })
            .WithMember<Line>("Subtotal", new() { Order = 3 });
        var vertical = style with { Layout = new StructureLayout.Flat(StructureTableShape.Long) };
        var wide = style with { Layout = new StructureLayout.Flat(StructureTableShape.Wide) };

        Require(changes.Length == 4 && result.Changes.SequenceEqual(changes));
        ItemLayoutContracts.Check(vertical, wide);
        var groups = wide with { Layout = new StructureLayout.Grouped(StructureTableShape.Wide) { Depth = 2 } };
        var twoGroups = result.After.RenderMarkdown(groups);
        Require(twoGroups.Contains("### 明細・7") && twoGroups.Contains("### 明細・8"));
        var byList = style with { Layout = new StructureLayout.Grouped(StructureTableShape.Long) };
        Require(result.After.RenderHtml(byList).Contains("<h3>明細</h3>"));
        RequireThrows(() => new StructureLayout.Grouped { Depth = 0 });
        RequireThrows(() => new StructureLayout.Flat((StructureTableShape)(-1)));
        RequireThrows(() => new StructureLayout.Grouped((StructureTableShape)100));
        var one = StructureSchema.From<SingleOrder>("single").Read(new(new(25)));
        foreach (var shape in new[] { StructureTableShape.Long, StructureTableShape.Wide })
        {
            var full = new StructureLayout.Flat(shape);
            var brief = full with { UseFullPath = false };
            Require(one.RenderMarkdown(style with { Layout = full }).Contains("Shipping・Amount"));
            var shortText = one.RenderHtml(style with { Layout = brief });
            Require(shortText.Contains(">Amount<") && !shortText.Contains("Shipping"));
        }
        Require(result.After.RenderMarkdown(wide).Contains("| 明細 | 単価 | 数量 | 小計 |") && result.After.RenderMarkdown(wide).Contains("| 7 | 50 | 2 | 100 |"));
        Require(result.After.RenderHtml(wide).Contains(">7</th><td>50</td><td>2</td><td>100</td>"));
        Require(result.RenderMarkdown(wide).Contains("100 → 50 (変更)") && result.RenderHtml(wide).Contains("100 → 50 (変更)"));
        Require(result.After.RenderMarkdown(vertical).Contains("| 明細 | 項目 | 値 |") && result.After.RenderMarkdown(vertical).Contains("| 7 | 単価 | 50 |"));
        Require(result.RenderMarkdown(vertical with { DifferencesOnly = true }).Contains("| 7 | 単価 | 100 | 50 | 変更 |") && !result.RenderMarkdown(vertical with { DifferencesOnly = true }).Contains("| 7 | 小計 |"));
        var labels = new StructureLabels
        {
            Key = "ID<", Root = "Order", Hidden = "Masqué", NotProjected = "Hors sélection",
            InlineSeparator = "<vers>", Collapsed = "Réduit"
        };
        var localized = groups with { Labels = labels };
        var custom = result.RenderHtml(localized);
        Require(custom.Contains(">ID&lt;</th>") && custom.Contains("100 &lt;vers&gt; 50"));
        var none = result.After.Values.Select(v => v.Path).ToArray();
        foreach (var shape in new[] { wide, vertical })
            Require(result.After.RenderMarkdown(shape with { HiddenPaths = none }).Contains("表示可能な行はありません"));
        var hidden = wide with { HiddenPaths = [changes.Single(c => c.After?.Value is 50m).Path] };
        Require(!result.RenderMarkdown(hidden).Contains("100 → 50") && result.RenderMarkdown(hidden).Contains("非表示の差分は1件"));
        Require(result.RenderMarkdown(hidden with { Labels = labels }).Contains("Masqué"));
        Require(result.RenderMarkdown(wide with { Labels = labels, DifferencesOnly = true }).Contains("Hors sélection"));
        var repeated = wide.WithMember<Line>("Quantity", new() { Order = 2, Label = _ => "単価" });
        Require(result.After.RenderMarkdown(repeated).Contains("| 明細 | 単価 | 単価 | 小計 |"));
        var attack = wide.WithMember<Line>("UnitPrice", new StructureItemStyle { Order = 1, Label = _ => "<X>|" }
            .WithFormat<decimal>((v, _) => $"<b>{v}</b>"));
        Require(result.After.RenderHtml(attack).Contains("&lt;X&gt;|") && !result.After.RenderHtml(attack).Contains("<b>50"));
        Require(result.After.RenderMarkdown(attack).Contains("&#60;X&#62;&#124;"));
        Require(result.Changes.SequenceEqual(changes));
        var sparse = result.RenderMarkdown(wide with { DifferencesOnly = true });
        Require(sparse.Contains("*未投影*") && !sparse.Contains("100 → 100"));
        var removed = schema.Compare(OrderCase.Before(), new(new(1200m), [new(9, 10, 1)]));
        var missing = removed.RenderMarkdown(wide);
        Require(missing.Contains("削除") && missing.Contains("追加") && removed.Changes.Count() == 3);
        Require(System.Net.WebUtility.HtmlDecode(removed.RenderHtml(wide with { Labels = labels })).Contains("Réduit"));
        var secondSchema = StructureSchema.From<Delivery>("delivery");
        var delivery = new Delivery([new([new(100), new(200)]), new([new(300)])], [new(500), new(600)]);
        var nested = secondSchema.Read(delivery);
        var sections = nested.RenderMarkdown(wide);
        Require(sections.Contains("### Packs・0・Parts") && sections.Contains("### Packs・1・Parts")
            && sections.Contains("### Fees"));
        foreach (var amount in new[] { 100, 200, 300, 500, 600 })
            Require(sections.Split($"| {amount} |").Length == 2);
        var mixed = nested.RenderHtml(wide);
        Require(mixed.Split("<table>").Length == 4 && mixed.Split("</table>").Length == 4);
    }

    private static void RequireThrows(Func<StructureLayout> create)
    {
        try { _ = create(); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("Invalid layout accepted.");
    }

    private sealed record SingleOrder(Fee Shipping);
    private sealed record Delivery(IReadOnlyList<Pack> Packs, IReadOnlyList<Fee> Fees);
    private sealed record Pack(IReadOnlyList<Fee> Parts);
    private sealed record Fee(int Amount);

    private static void Require(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? check = null)
    {
        if (!ok) throw new InvalidOperationException(check);
    }
}
