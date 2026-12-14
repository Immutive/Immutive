using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class ItemLayoutContracts
{
    private sealed record Item(int Id, int Price, int Count);
    private sealed record Invoice(string Id, IReadOnlyList<Item> Items);
    private sealed record Batch(IReadOnlyList<Invoice> Invoices);

    internal static void Check(StructureStyle longTable, StructureStyle wideTable)
    {
        int reads = 0;
        var item = StructureSchema.Define<Item>("item", b =>
        {
            b.Scalar("Count", x => x.Count, _ => "数量", order: 2);
            b.Scalar("Price", x => { reads++; return x.Price; }, _ => "単価", order: 1);
        });
        var invoice = StructureSchema.Define<Invoice>("invoice", b =>
            b.Repeat("Items", x => x.Items, x => x.Id, item, label: _ => "明細"));
        var before = new Invoice("A", [new(7, 700, 1), new(8, 800, 2)]);
        var after = new Invoice("a", [new(7, 701, 1), new(8, 800, 2)]);
        var result = invoice.Compare(before, after);
        var change = result.Changes.Single();
        Require(reads == 4);

        // 明細 7 の見出しを、同じ項目を持つ明細 8 に流用しない。
        var local = new StructureItemStyle { Label = _ => "特別単価" };
        var vertical = result.After.RenderMarkdown(longTable.WithPath(change.Path, local));
        Require(vertical.Contains("| 7 | 特別単価 | 701 |") && vertical.Contains("| 8 | 単価 | 800 |"));
        var lines = result.After.RenderMarkdown(wideTable.WithPath(change.Path, local)).Split('\n');
        var headers = lines.Single(line => line.Contains("特別単価")).Split('|', StringSplitOptions.TrimEntries);
        var special = Array.IndexOf(headers, "特別単価");
        var normal = Array.IndexOf(headers, "単価");
        Require(special >= 0 && normal >= 0);
        var first = lines.Single(line => line.StartsWith("| 7 |", StringComparison.Ordinal)).Split('|', StringSplitOptions.TrimEntries);
        var second = lines.Single(line => line.StartsWith("| 8 |", StringComparison.Ordinal)).Split('|', StringSplitOptions.TrimEntries);
        Require(first[special] == "701" && second[special] != "800" && first[normal] != "701" && second[normal] == "800");

        // 先頭の単価が隠れても、後続の単価は数量より先に表示する。
        var hidden = new StructureItemStyle { Hidden = true, Label = _ => throw new InvalidOperationException("非表示の見出し") }
            .WithFormat<int>((_, _) => throw new InvalidOperationException("非表示の書式"));
        Require(result.After.RenderMarkdown(wideTable.WithPath(change.Path, hidden)).Contains("| 明細 | 単価 | 数量 |"));
        foreach (var style in new[] { longTable, wideTable })
        {
            var output = result.RenderHtml(style.WithPath(change.Path, hidden));
            Require(!output.Contains("700") && !output.Contains("701") && output.Contains("800"));
        }
        Require(reads == 4 && result.Changes.Single() == change);

        var third = new Invoice("A", [.. before.Items, new(9, 900, 3)]);
        var read = invoice.Read(third);
        var hideTwo = read.Values.Where(v => v.Value is 700 or 2).Select(v => v.Path).ToArray();
        var sparse = read.RenderMarkdown(wideTable with { HiddenPaths = hideTwo });
        Require(sparse.Contains("| 明細 | 単価 | 数量 |") && sparse.Contains("| 7 | *非表示* | 1 |"));
        var delta = invoice.Compare(third, new Invoice("A", [new(7, 700, 9), new(8, 801, 2), new(9, 901, 4)]));
        Require(delta.RenderMarkdown(wideTable with { DifferencesOnly = true }).Contains("| 明細 | 単価 | 数量 |"));
        var partial = invoice.Compare(before, new Invoice("A", [new(7, 700, 9), new(8, 801, 2)]));
        Require(partial.RenderMarkdown(wideTable with { DifferencesOnly = true }).Contains("| 明細 | 単価 | 数量 |"));

        foreach (var style in new[] { longTable, wideTable })
        {
            var key = new StructureItemStyle().WithKeyFormat<int>((_, _) => throw new InvalidOperationException("出力のない明細のキー"));
            var nothing = result.RenderMarkdown(style.WithMember<Invoice>("Items", key) with
                { DifferencesOnly = true, HiddenPaths = [change.Path] });
            Require(nothing.Contains("非表示の差分は1件") && !nothing.Contains("|"));
        }

        // 外側のキーは同じ請求書を指す。先頭の明細が削除されても両側の表記が必要。
        var batch = StructureSchema.Define<Batch>("batch", b =>
            b.Repeat("Invoices", x => x.Invoices, x => x.Id, invoice, StringComparer.OrdinalIgnoreCase, "ignore-case"));
        var hiddenChild = batch.Compare(new([before]), new([after]));
        var hiddenPath = hiddenChild.Changes.Single().Path;
        foreach (var style in new[] { longTable, wideTable })
        {
            var fail = new StructureItemStyle().WithKeyFormat<string>((_, _) => throw new InvalidOperationException("出力のない親のキー"));
            var text = hiddenChild.RenderHtml(style.WithMember<Batch>("Invoices", fail) with
                { HiddenPaths = [hiddenPath], DifferencesOnly = true });
            Require(!text.Contains("<table") && text.Contains("非表示の差分は1件"));
        }

        var keys = new StructureItemStyle()
            .WithKeyFormat<string>((id, _) => "旧" + id, StructureSide.Before)
            .WithKeyFormat<string>((id, _) => "新" + id, StructureSide.After);
        foreach (var updated in new[] { after, after with { Items = [new(8, 801, 2)] } })
        {
            var comparison = batch.Compare(new([before]), new([updated]));
            foreach (var style in new[] { longTable, wideTable })
            {
                var text = comparison.RenderMarkdown(style.WithMember<Batch>("Invoices", keys));
                Require(text.Contains("旧A") && text.Contains("新a"));
            }
        }
    }

    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? check = null)
    {
        if (!ok) throw new InvalidOperationException(check);
    }
}
