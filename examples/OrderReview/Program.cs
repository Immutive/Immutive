using System.Globalization;
using System.Net;
using OrderExample;
using Immutive.StructuralView;

if (args is ["--save-screens" or "--restore-screens", ..])
{
    Environment.ExitCode = ScreenExample.Run(args);
    return;
}

var before = OrderCase.Before();
var after = OrderCase.After();

var schema = Order.StructureSchema;
var fields = Order.StructureFields;
// Follow line 7 by ID even if it moves to a different position.
// 明細が移動しても ID 7 の単価と小計を追跡する。
var line = fields.Lines.ByKey(7);
var selected = schema.Select(fields.Shipping.Cost, line.UnitPrice, line.Subtotal);

// These are two independent examples. After a comparison, use comparison.After to read the new values.
// 単独の読み取りと比較を両方試す。比較済みなら comparison.After から同じ値を読める。
StructureTree tree = selected.Read(after);
var comparison = selected.Compare(before, after);

var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var japanese = new StructureStyle { UICulture = ja, Culture = ja, PathSeparator = "・" };
var english = new StructureStyle { UICulture = en, Culture = en };
var markdown = comparison.RenderMarkdown(japanese);
var html = comparison.RenderHtml(english);

StructureDisplayTree current = tree.ForDisplay(japanese);
var customer = japanese.WithMember<Order>(nameof(Order.Shipping), new() { Hidden = true });
var screen = comparison.ForDisplay(customer);
var price = screen.After.Values.Single();
var previous = screen.GetCounterpart(price);
Console.WriteLine($"{price.DisplayPath}  {previous?.Text} → {price.Text}  {price.Status}");
Require(current.Root!.Children.Count == 2 && current.Values.Count() == 3, "表示用ツリーの探索");
Require(screen.ChangeCount == 2 && screen.HiddenChangeCount == 1 &&
    price.DisplayPath == "明細・7・単価" && previous?.Text == "100" && price.Text == "50" &&
    price.Status == "変更", "購入者に表示する差分");

foreach (var item in screen.Changes)
{
    if (item.Visibility == StructureChangeVisibility.Hidden) continue;
    var node = item.After ?? item.Before;
    Console.WriteLine($"{item.Change.Kind}  {node?.DisplayPath}  {item.Visibility}");
}

var compact = japanese.WithMember<Order>(nameof(Order.Shipping),
    new() { Flatten = true, FlattenSeparator = "・" });
var review = comparison.ForDisplay(japanese, compact);
foreach (var (leftNode, rightNode) in review.EnumeratePairs(StructureComparisonOrder.Before))
    Console.WriteLine($"{leftNode?.Depth} {leftNode?.Name} → {rightNode?.Depth} {rightNode?.Name}");

var treeMarkdown = comparison.RenderMarkdown(japanese with { Layout = new StructureLayout.Tree() });
var grouped = comparison.RenderHtml(japanese with { Layout = new StructureLayout.Grouped() });
var wide = japanese with { Layout = new StructureLayout.Flat(StructureTableShape.Wide) };
var vertical = japanese with { Layout = new StructureLayout.Flat(StructureTableShape.Long) };
var byLine = japanese with { Layout = new StructureLayout.Grouped(StructureTableShape.Wide) { Depth = 2 } };
var byShipping = japanese.WithMember<Order>(nameof(Order.Shipping), new() { Order = 1 });
var table = comparison.RenderMarkdown(byShipping);
Require(treeMarkdown.Contains("送料") && grouped.Contains("<table") &&
    table.IndexOf("配送・送料", StringComparison.Ordinal) < table.IndexOf("明細・7・単価", StringComparison.Ordinal),
    "同じ差分の配置変更");

Require(comparison.After.RenderHtml(wide).Contains(">50</td>") &&
    comparison.RenderMarkdown(vertical).Contains("| 7 | 単価 | 100 | 50 | 変更 |") &&
    comparison.After.RenderMarkdown(byLine).Contains("### 明細・7"), "明細を表にする");

Console.Write(markdown);
if (args.Length == 1)
{
    Directory.CreateDirectory(args[0]);
    OrderLayouts.Write(args[0]);
    File.WriteAllText(Path.Combine(args[0], "order.md"), markdown);
    File.WriteAllText(Path.Combine(args[0], "order.html"), html);
}

Require(tree.Values.Select(v => v.Value).SequenceEqual([1500.5m, 50m, 100m]), "明細 7 の取得");
Require(comparison.Changes.Count() == 2, "送料と単価の 2 件");
Require(markdown.Contains("配送・送料") && markdown.Contains("明細・7・単価"), "日本語の経路");
Require(WebUtility.HtmlDecode(html).Contains("Delivery / Shipping fee"), "英語の経路");

// Exclude the internal cost and give the unit price an ID that survives a property rename.
// 仕入れ原価を除外し、単価はプロパティ名と独立した ID で参照する。
var stored = new StoredOrder([new(7, 100m, 60m)]);
var storedValues = StoredOrder.StructureSchema.Read(stored).Values.ToArray();
Require(storedValues.Length == 2 && storedValues.Any(v => v is
    { Path: [{ MemberId: "Lines" }, { Key: 7 }, { MemberId: "price" }], Value: 100m }), "明細のキーと単価の ID");

// Show the tracking number first. Localize the fee label and keep the same number format.
// 伝票番号を先に表示し、送料には言語に応じた名前と共通の数値書式を使う。
var notice = ShippingNotice.StructureSchema.Read(new ShippingNotice(1200m, "X7"));
var slip = notice.RenderMarkdown(japanese);
Require(slip.Contains("No.") && slip.Contains("送料") && slip.Contains("1,200.00") &&
    slip.IndexOf("No.", StringComparison.Ordinal) < slip.IndexOf("送料", StringComparison.Ordinal) &&
    notice.RenderHtml(english).Contains("Shipping fee"), "配送伝票の表示名と順序");

// Switch languages in the field picker before loading an order.
// 入力を渡さずに選択画面の表示言語を切り替える。
var cost = schema.GetField<decimal>(nameof(Order.Shipping), nameof(ShippingOptions.Cost));
var group = schema.GetParent(cost.Info)!;
Require(group.GetDisplayName(ja) == "配送" && group.GetDisplayName(en) == "Delivery", "親の翻訳");
var saved = selected.SaveSelection();
var restored = schema.RestoreSelection(saved);
var replay = restored.Compare(before, after);
Require(replay.RenderHtml(english) == html && replay.RenderMarkdown(japanese) == markdown, "別言語での復元");

// A text filter sees the formatted price. A value filter sees the original decimal.
// 表示文字列に対する条件と、値そのものに対する条件を使い分ける。
var lines = fields.Lines;
var display = japanese with { NumberFormat = "N2" };
var byText = lines.WhereDisplayValue(lines.UnitPrice, display, text => text == "100.00");
var byValue = lines.Where(lines.UnitPrice, amount => amount >= 100m);
var prices = schema.Select(byValue.UnitPrice);
var original = prices.Read(before);
var path = original.Values.Single().Path;

var revised = prices.Read(after);
var result = prices.CompareTrees(original, revised);
bool found = result.After.TryGetNode(path, out var unitPrice);
Require(!revised.TryGetNode(path, out _) && !revised.Values.Any(), "変更後だけでは条件外");
Require(found && unitPrice?.Value is 50m &&
    result.Changes.Single() is { Kind: StructureChangeKind.Modified, Before.Value: 100m, After.Value: 50m },
    "単価が下がって条件から外れた明細");

var byTextChange = schema.Select(byText.UnitPrice).Compare(before, after).Changes.Single();
Require(byTextChange is { Before.Value: 100m, After.Value: 50m }, "表示文字列が片側で一致した明細");

// Count changes as they arrive to avoid building a list.
// 変更の件数だけが必要な場合は、その場で数える。
var counter = new ChangeCounter();
selected.VisitChanges(before, after, ref counter);
Require(counter.Count == 2, "一度の走査で変更を数える");

// Share one selection across generated and manual definitions for arrays and read-only lists.
// 配列と読み取り専用リストの選択を、生成した定義と手書きの定義で共有する。
AdjustmentExample.Check(Adjustments.StructureSchema);
AdjustmentExample.Check(AdjustmentExample.Define());

StockExample.CheckManual();
ScreenExample.Check();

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
