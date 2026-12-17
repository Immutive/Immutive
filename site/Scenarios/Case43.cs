// Input: ID of the first line | 先頭の明細 ID
// Try: Reverse three lines. Compare the two display orders and check how much of the reorder is visible when lines are hidden. | 3 件の明細を逆順にします。変更前順と変更後順を比べ、明細を隠すと並べ替えがどこまで見えるか確認します。
using Immutive.StructuralView;

namespace Scenarios.Case43;

[GenerateStructureSchema("order")]
internal sealed record Order(Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id);

public static class Example
{
    public static string Run(int input)
    {
        var before = new Order([new(input), new(100), new(101)]);
        var after = new Order(before.Lines.Reverse().ToArray());
        var comparison = Order.StructureSchema.Compare(before, after);

        string Show(params int[] hidden)
        {
            var lines = StructurePath.Root.AppendMember(nameof(Order.Lines));
            var screen = comparison.ForDisplay(new StructureStyle
            {
                HiddenPaths = hidden.Select(id => lines.AppendKey(id)).ToArray()
            });
            string OrderOf(StructureComparisonOrder priority) =>
                string.Join(", ", screen.EnumeratePairs(priority)
                    .Select(pair => pair.Before ?? pair.After!)
                    .Where(node => node.Depth == 2 && node.SourceIndex.HasValue)
                    .Select(node => node.GetSourcePath()[1].Key));

            var change = screen.Changes.Single();
            return $"{OrderOf(StructureComparisonOrder.Before)} → {OrderOf(StructureComparisonOrder.After)}" +
                   $"   {change.Change.Kind} ({change.Visibility})";
        }

        return string.Join("\n", Show(), Show(100), Show(100, 101));
    }
}
