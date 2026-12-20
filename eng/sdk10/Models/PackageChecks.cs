using Immutive.StructuralView;

namespace Shop;

public static class PackageChecks
{
    public static void Run()
    {
        var schema = Order.StructureSchema;
        var lines = Order.StructureFields.Lines;
        var price = lines.ByKey(7).Price;
        var selection = schema.Select(price);
        var before = new Order([new(7, 100m), new(8, 90m)]);
        var after = new Order([new(8, null), new(7, 50m)], ["red", "blue"]);
        var change = selection.Compare(before, after).Changes.Single();
        if (change.Kind != StructureChangeKind.Modified || change.Before?.Value is not 100m ||
            change.After?.Value is not 50m || change.Path[1].Key is not 7)
            throw new InvalidOperationException("順番を変更した明細 7 の価格差が一致しません。");
        var values = schema.Select(lines.ByKey(8).Price, lines.ByKey(9).Price).Read(after).Values.ToArray();
        if (values is not [{ Status: StructureValueStatus.Present, Value: null }, { Status: StructureValueStatus.Missing }])
            throw new InvalidOperationException("価格が null の明細 8 と、存在しない明細 9 を区別できません。");
        if (schema.Select(Order.StructureFields.Tags.ByIndex(1)).Read(after).Values.Single().Value is not "blue")
            throw new InvalidOperationException("位置で選んだタグが一致しません。");
        if (new StructureStyle() is not { UseDefaults: true, DifferencesOnly: true, Layout: null, PathSeparator: " / " } ||
            new StructureLayout.Flat() is not { UseFullPath: true, Shape: StructureTableShape.Path } ||
            new StructureLayout.Grouped().Depth != 1)
            throw new InvalidOperationException("表示の既定値が変わっています。");

        var fields = Catalog.Stock.StructureFields;
        var stock = new Catalog.Stock(new() { ["A"] = new(3) }, ["B"]);
        var picked = Catalog.Stock.StructureSchema.Select(fields.Prices.Key("A"),
            fields.Prices.ByKey("A").Key, fields.Codes.ByKey("B"));
        if (!picked.Read(stock).Values.Select(v => v.Value).SequenceEqual(["A", 3, "B"]))
            throw new InvalidOperationException("辞書のキー、同名の項目、集合の要素が一致しません。");
        if (new StructureLayout.Flat() is not { ComparisonOrder: StructureComparisonOrder.After,
            ChangedSubtreeDepth: 0, InlineValues: false } || !new StructureLayout.Flat(StructureTableShape.Wide).InlineValues)
            throw new InvalidOperationException("比較表の既定値が変わっています。");

        // 定義済みの項目と追加した項目の両方を保存する。同じ配置を実行時の情報からも選ぶ。
        var quote = schema.ExtendAll("quote", "DoublePrice", (Line line) => line.Price * 2, out var extra);
        var saved = quote.Select(price, lines.ByKey(7).Get(extra)).SaveSelection();
        var repeat = quote.GetFields().Single(f => f.MemberId == "Lines");
        var byKey = StructureElementSelector.ByKey(repeat, 7);
        StructureSelection<Order> Find(string id) =>
            quote.GetSelection(quote.GetDescendants(repeat).Single(f => f.MemberId == id), byKey);
        var shared = schema.ExtendShared(lines.Source.Element, "quote", "DoublePrice", line => line.Price * 2, out var other);
        if (saved != quote.Select(Find("Price"), Find("DoublePrice")).SaveSelection() ||
            saved != shared.Select(price, lines.ByKey(7).Get(other)).SaveSelection() ||
            !shared.RestoreSelection(saved).Read(after).Values.Select(v => v.Value).SequenceEqual([50m, 100m]))
            throw new InvalidOperationException("同じ明細の項目を保存・復元できません。");

        var flags = StructureFlags.Set<FileAccess>("access", out var bits);
        var all = flags.Select(bits.AllKeys()).SaveSelection();
        var bit = flags.Select(bits.Key(FileAccess.Write)).SaveSelection();
        if (flags.RestoreSelection(all).Read(FileAccess.ReadWrite).Values.Select(v => v.Value).ToArray()
                is not [FileAccess.Read, FileAccess.Write] ||
            flags.RestoreSelection(bit).Read(FileAccess.ReadWrite).Values.Single().Value is not FileAccess.Write)
            throw new InvalidOperationException("全ビットと個別ビットの選択を復元できません。");

        var report = selection.Compare(before, after).ForDisplay(new StructureStyle
        {
            Culture = System.Globalization.CultureInfo.InvariantCulture,
            UICulture = System.Globalization.CultureInfo.GetCultureInfo("en")
        });
        var layout = new StructureLayout.Flat();
        using var json = new StringWriter();
        using var xml = new StringWriter();
        report.WriteJson(json, layout);
        report.WriteXml(xml, layout);
        if (report.RenderJson(layout) != json.ToString() || report.RenderXml(layout) != xml.ToString())
            throw new InvalidOperationException("文字列と TextWriter の出力が異なります。");
        using var document = System.Text.Json.JsonDocument.Parse(json.ToString());
        // A flat report also lists the unchanged ancestors of the modified price.
        // 平らな表には、変更した単価の上にあるグループも出力される。
        var jsonCells = document.RootElement.GetProperty("blocks").EnumerateArray().Single()
            .GetProperty("rows").EnumerateArray().Select(r => r.EnumerateArray().Select(c => c.GetString()).ToArray())
            .Single(cells => cells.Last() == "Modified");
        var xmlCells = System.Xml.Linq.XElement.Parse(xml.ToString()).Descendants("row")
            .Select(r => r.Elements("cell").Select(c => c.Value).ToArray()).Single(cells => cells.Last() == "Modified");
        if (jsonCells is not ["Lines / 7 / Price", "100", "50", "Modified"] || !jsonCells.SequenceEqual(xmlCells))
            throw new InvalidOperationException($"価格 100 → 50 を確認できません。{json} / {xml}");
    }
}

[GenerateStructureSchema("orders")]
public sealed record Order(IReadOnlyList<Line> Lines, string[]? Tags = null);
public sealed record Line([property: StructureSchemaKey] int Id, decimal? Price);

public static class Catalog
{
    [GenerateStructureSchema("stock")]
    public sealed record Stock(Dictionary<string, Entry> Prices, HashSet<string> Codes);
}
public sealed record Entry(int Key);
