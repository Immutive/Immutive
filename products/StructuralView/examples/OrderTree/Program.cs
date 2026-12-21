using System.Globalization;
using OrderExample;
using Immutive.StructuralView;

var schema = StructureSchema.From<Order>("orders");
var cost = schema.GetField<decimal>(nameof(Order.Shipping), nameof(ShippingOptions.Cost));
var lines = schema.GetRepeat<Line>(nameof(Order.Lines));
var line = lines.ByKey(7);
var selected = schema.Select(
    cost,
    line.Get(lines.Element.GetField<decimal>(nameof(Line.UnitPrice))),
    line.Get(lines.Element.GetField<decimal>(nameof(Line.Subtotal))));

var before = OrderCase.Before();
var after = OrderCase.After();
var comparison = selected.Compare(before, after);
StructureTree tree = comparison.After;
if (comparison.Changes.Count() != 2)
    throw new InvalidOperationException("送料と単価の 2 件が変わる想定です。");
var linePath = StructurePath.Root.AppendMember(nameof(Order.Lines)).AppendKey(7);
var pricePath = linePath.AppendMember(nameof(Line.UnitPrice));
if (tree.TryGetNode(linePath, out var row))
{
    var relative = pricePath.RelativeTo(row.Path);
    if (!row.TryGetNode(relative, out var price) || price.Value is not 50m)
        throw new InvalidOperationException("明細 7 の単価を確認してください。");

    var values = row.EnumerateScalars().ToArray();
    if (values.All(item => item.Path.LastSegment?.MemberId != nameof(Line.UnitPrice)))
        throw new InvalidOperationException("単価が明細に含まれていません。");
}
else throw new InvalidOperationException("明細 7 がありません。");

var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var japanese = RenderTree(tree.Root, ja, ja);
var english = RenderTree(tree.Root, en, en);
Console.Write(japanese);

// Check both selection order and tree traversal against the same read.
// 同じ取得結果を、選択順の値とツリーの両方で確認する。
var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "order.txt"));
if (!tree.Values.Select(v => v.Value).SequenceEqual([1500.5m, 50m, 100m]) ||
    japanese != expected.ReplaceLineEndings("\n") || !english.Contains("Shipping fee = 1,500.50"))
    throw new InvalidOperationException("注文の値または表示が期待と異なります。");

// Restore the same selection on the generated schema to compare both results.
// 生成した定義でも同じ選択を復元して照合する。
var generated = Order.StructureSchema.RestoreSelection(selected.SaveSelection()).Read(after);
if (japanese != RenderTree(generated.Root, ja, ja) || english != RenderTree(generated.Root, en, en))
    throw new InvalidOperationException("生成した定義と Reflection で表示が異なります。");

AdjustmentExample.Check(StructureSchema.From<Adjustments>("adjustments"));
StockExample.Check(StructureSchema.From<Stock>("stock"));

static string RenderTree(StructureNode root, CultureInfo uiCulture, CultureInfo culture)
{
    using var output = new StringWriter(culture) { NewLine = "\n" };
    WriteChildren(root, "");
    return output.ToString();

    void WriteChildren(StructureNode parent, string indent)
    {
        foreach (var node in parent.Children)
        {
            var label = node.Path[^1].Key is int id
                ? FormattableString.Invariant($"[Id={id}]")
                : node.GetDisplayName(uiCulture);
            output.Write(indent + label.ReplaceLineEndings(" "));
            if (node.Kind == StructureNodeKind.Group)
            {
                output.WriteLine();
                WriteChildren(node, indent + "  ");
                continue;
            }

            // Read only scalar values and format every amount with two decimal places.
            // 単一値だけを読み、金額はすべて小数点以下 2 桁でそろえる。
            var text = node.Value switch
            {
                null => "(null)",
                decimal amount => amount.ToString("N2", culture),
                var value => Convert.ToString(value, culture) ?? ""
            };
            output.WriteLine(" = " + text.ReplaceLineEndings(" "));
        }
    }
}
