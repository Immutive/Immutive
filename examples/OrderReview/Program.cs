using System.Globalization;
using System.Net;
using OrderExample;
using Immutive.StructuralView;

var before = OrderCase.Before();
var after = OrderCase.After();

var view = OrderStructure.View;
var shipping = OrderStructure.Fields.Shipping;
var line = OrderStructure.Fields.Lines.ByKey(7);
var fields = OrderStructure.Children.Lines.Fields;
var selected = view.Select(
    shipping.Get(OrderStructure.Children.Shipping.Fields.Cost),
    line.Get(fields.UnitPrice),
    line.Get(fields.Subtotal));

var values = selected.Read(after).Values;
var comparison = selected.Compare(before, after);

var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var japanese = new StructureStyle { UICulture = ja, Culture = ja, PathSeparator = "・" };
var english = new StructureStyle { UICulture = en, Culture = en };
var markdown = comparison.RenderMarkdown(japanese);
var html = comparison.RenderHtml(english);

var tree = comparison.RenderMarkdown(japanese with { Layout = StructureLayout.Tree });
var grouped = comparison.RenderHtml(japanese with { Layout = StructureLayout.Grouped });
var byShipping = japanese.WithMember<Order>(nameof(Order.Shipping), new() { Order = 1 });
var table = comparison.RenderMarkdown(byShipping);
Require(tree.Contains("送料") && grouped.Contains("<table") &&
    table.IndexOf("配送・送料", StringComparison.Ordinal) < table.IndexOf("明細・7・単価", StringComparison.Ordinal),
    "同じ差分の配置変更");

Console.Write(markdown);
if (args.Length == 1)
{
    Directory.CreateDirectory(args[0]);
    File.WriteAllText(Path.Combine(args[0], "order.md"), markdown);
    File.WriteAllText(Path.Combine(args[0], "order.html"), html);
}

Require(values.Select(v => v.Value).SequenceEqual([1500.5m, 50m, 100m]), "明細 7 の取得");
Require(comparison.Changes.Count() == 2, "送料と単価の 2 件");
Require(markdown.Contains("配送・送料") && markdown.Contains("明細・7・単価"), "日本語の経路");
Require(WebUtility.HtmlDecode(html).Contains("Delivery / Shipping fee"), "英語の経路");

// 入力を渡さずに選択画面の表示言語を切り替える。
var cost = view.Field<decimal>(nameof(Order.Shipping), nameof(ShippingOptions.Cost));
var group = view.GetParent(cost.Info)!;
Require(group.GetDisplayName(ja) == "配送" && group.GetDisplayName(en) == "Delivery", "親の翻訳");
var saved = selected.SaveSelection();
var restored = view.RestoreSelection(saved);
var replay = restored.Compare(before, after);
Require(replay.RenderHtml(english) == html && replay.RenderMarkdown(japanese) == markdown, "別言語での復元");

// 表示文字列に対する条件と、値そのものに対する条件を使い分ける。
var lines = OrderStructure.Fields.Lines;
var display = japanese with { NumberFormat = "N2" };
var byText = lines.WhereDisplayValue(fields.UnitPrice, display, text => text == "100.00");
var byValue = lines.Where(fields.UnitPrice, amount => amount >= 100m);
foreach (var row in new[] { byText, byValue })
{
    var result = view.Select(row.Get(fields.UnitPrice)).Compare(before, after);
    var change = result.Changes.Single();
    Require(Equals(change.Before?.Value, 100m) && Equals(change.After?.Value, 50m), "片側が一致した行");
}

// 変更の件数だけが必要な場合は、その場で数える。
var counter = new ChangeCounter();
selected.VisitChanges(before, after, ref counter);
Require(counter.Count == 2, "一度の走査で変更を数える");

static void Require(bool ok, string operation)
{
    if (!ok) throw new InvalidOperationException(operation);
}

internal struct ChangeCounter : IStructureChangeVisitor
{
    public int Count { get; private set; }

    public bool Modified<TValue>(in StructureVisitPath path, TValue before, TValue after)
    {
        Count++;
        return true;
    }

    public bool Structural(StructureChange change)
    {
        Count++;
        return true;
    }
}
