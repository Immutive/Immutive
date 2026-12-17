// Input: Quantity on the new line | 追加明細の数量
// Try: Add line 3 with this quantity. Reuse one display to compare a collapsed report in the old order and an expanded report in the new order. | この数量で明細 3 を追加します。表示結果を再利用し、追加を折りたたんだ変更前順と展開した変更後順を比べます。
using Immutive.StructuralView;

namespace Scenarios.Case36;

[GenerateStructureSchema("order")]
internal sealed record Order(Line[] Lines);
internal sealed record Line([property: StructureSchemaKey, StructureSchemaIgnore] int Id, int Quantity);

public static class Example
{
    public static string Run(int input)
    {
        var before = new Order([new(1, 10), new(2, 20)]);
        var after = new Order([new(2, 21), new(1, 11), new(3, input)]);
        var screen = Order.StructureSchema.Compare(before, after).ForDisplay(new StructureStyle());

        var summary = new StructureLayout.Flat
        {
            InlineValues = true,
            ComparisonOrder = StructureComparisonOrder.Before,
            ChangedSubtreeDepth = 0
        };
        var details = summary with
        {
            ComparisonOrder = StructureComparisonOrder.After,
            ChangedSubtreeDepth = null
        };
        return $"Before order\n{screen.RenderMarkdown(summary)}\nAfter order\n{screen.RenderMarkdown(details)}";
    }
}
