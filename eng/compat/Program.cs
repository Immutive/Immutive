using System.Security.Cryptography;
using Immutive.StructuralView;
using Shop;

if (args[0] == "binding")
{
    Contracts.CheckPreviousBinding();
    return;
}
await Run(args);

static async Task Run(string[] args)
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

#if CANDIDATE
    var fields = Catalog.Stock.StructureFields;
    var stock = new Catalog.Stock(new() { ["A"] = new(3) }, ["B"]);
    var picked = Catalog.Stock.StructureSchema.Select(fields.Prices.Key("A"),
        fields.Prices.ByKey("A").Key, fields.Codes.ByKey("B"));
    if (!picked.Read(stock).Values.Select(v => v.Value).SequenceEqual(["A", 3, "B"]))
        throw new InvalidOperationException("辞書のキー、同名の項目、集合の要素が一致しません。");
    if (new StructureLayout.Flat() is not { ComparisonOrder: StructureComparisonOrder.After,
        ChangedSubtreeDepth: 0, InlineValues: false } || !new StructureLayout.Flat(StructureTableShape.Wide).InlineValues)
        throw new InvalidOperationException("比較表の既定値が変わっています。");

    // 更新前からある項目と追加した項目の両方を保存する。同じ配置を実行時の情報からも選ぶ。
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
    File.WriteAllText("extended.json", saved);
#endif

    if (args[0] == "inspect")
    {
        File.WriteAllText("selection.json", selection.SaveSelection());
        await Contracts.WriteAsync(args[1]);
    }
    else if (args[0] == "downgrade")
    {
        var extended = File.ReadAllText(args[1]);
        try
        {
            schema.RestoreSelection(extended);
            throw new InvalidOperationException("追加項目を持たない定義が選択を受け入れました。");
        }
        catch (ArgumentException)
        {
            // 旧定義で改めて価格だけを選び直す。復元できなかった設定は残しておく。
            var revised = schema.Select(price).SaveSelection();
            if (schema.RestoreSelection(revised).Read(after).Values.Single().Value is not 50m)
                throw new InvalidOperationException("旧定義で価格を選び直せません。");
        }
    }
    else if (args[0] == "binary")
    {
        // Two packages can share a version. Check the DLL loaded by this process.
        // 同じ版のパッケージも区別できるように、実際に読み込んだ DLL を照合する。
        var location = typeof(StructureSchema).Assembly.Location;
        var digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(location)));
        if (location != Path.Combine(AppContext.BaseDirectory, "Immutive.StructuralView.dll") || digest != args[1])
            throw new InvalidOperationException($"使用した DLL が異なります。{location} SHA-256 {digest}、期待値 {args[1]}");
        File.WriteAllText(args[2], selection.SaveSelection());
        CheckRestored(args[3]);
#if BINARY_CLIENT
        // Both clients restore all keys. Only the v0.4.0 client can also load a single bit.
        // 全ビットの選択は両版で復元できる。個別ビットを読み込めるのは v0.4.0 以降。
        var flags = StructureFlags.Set<FileAccess>("access", out var bits);
        if (args[4] == "save-all")
            File.WriteAllText("all.json", flags.Select(bits.AllKeys()).SaveSelection());
        if (flags.RestoreSelection(File.ReadAllText("all.json")).Read(FileAccess.ReadWrite).Values
                .Select(v => v.Value).ToArray() is not [FileAccess.Read, FileAccess.Write])
            throw new InvalidOperationException("全ビットの選択を復元できません。");
#if REPORT_CLIENT
        File.WriteAllText(args[2] + ".bit", flags.Select(bits.Key(FileAccess.Write)).SaveSelection());
        var restored = flags.RestoreSelection(File.ReadAllText(args[3] + ".bit"));
        if (restored.Read(FileAccess.ReadWrite).Values.Single().Value is not FileAccess.Write)
            throw new InvalidOperationException("別の版で保存した個別ビットの選択を復元できません。");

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
#else
        if (args[4] == "save-bit")
        {
            var bit = flags.Select(bits.Key(FileAccess.Write)).SaveSelection();
            File.WriteAllText("bit.json", bit);
            if (flags.RestoreSelection(bit).Read(FileAccess.ReadWrite).Values.Single().Value is not FileAccess.Write)
                throw new InvalidOperationException("個別ビットの選択を復元できません。");
        }
        if (args[4] == "reject-bit")
        {
            try { flags.RestoreSelection(File.ReadAllText("bit.json")); }
            catch (StructureSelectionRestoreException error) when (error.Errors.Single().SelectionIndex == 0) { return; }
            throw new InvalidOperationException("旧版が未対応の列挙キーを受理しました。");
        }
#endif
#endif
    }
    else
        CheckRestored(args[0]);

    void CheckRestored(string file)
    {
        var restored = schema.RestoreSelection(File.ReadAllText(file));
        var left = restored.Read(before).Values.Single();
        var right = restored.Read(after).Values.Single();
        if (left is not { Status: StructureValueStatus.Present, Value: 100m } || left.Path[1].Key is not 7 ||
            right is not { Status: StructureValueStatus.Present, Value: 50m } || right.Path[1].Key is not 7)
            throw new InvalidOperationException($"保存した明細 7 の価格を復元できません。{file}");
    }
}

namespace Shop
{
    [GenerateStructureSchema("orders")]
    public sealed record Order(IReadOnlyList<Line> Lines, string[]? Tags = null);
    public sealed record Line([property: StructureSchemaKey] int Id, decimal? Price);

#if CANDIDATE
    public static class Catalog
    {
        [GenerateStructureSchema("stock")]
        public sealed record Stock(Dictionary<string, Entry> Prices, HashSet<string> Codes);
    }
    public sealed record Entry(int Key);
#endif
}
