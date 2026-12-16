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
    else if (schema.RestoreSelection(File.ReadAllText(args[0])).Read(after).Values.Single().Value is not 50m)
        throw new InvalidOperationException("保存した明細 7 の価格を復元できません。");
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
