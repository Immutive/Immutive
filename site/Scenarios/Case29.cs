// Input: New shipping fee | 変更後の送料
// Try: Lower the fee from 100. Flatten the shipping group on the right and check that both sides still refer to one change. | 送料を 100 から引き下げます。右側だけ配送グループを 1 段にまとめても、左右が同じ変更を示すことを確認してください。
using System.Globalization;
using Immutive.StructuralView;

namespace Scenarios.Case29;

[GenerateStructureSchema("orders")]
internal sealed record Order(Delivery Shipping);
internal sealed record Delivery(int Fee);

public static class Example
{
    public static string Run(int input)
    {
        var comparison = Order.StructureSchema.Compare(new Order(new(100)), new Order(new(input)));
        var left = new StructureStyle
        {
            PathSeparator = " / ", Culture = CultureInfo.GetCultureInfo("en-US"), NumberFormat = "F2"
        };
        var right = (left with { Culture = CultureInfo.GetCultureInfo("de-DE") })
            .WithMember(Order.StructureFields.Shipping.Source, new() { Flatten = true, FlattenSeparator = " - " });

        // Pair the nodes through the comparison even though they appear at different depths.
        // 左右の表示階層が違っても、比較結果から対応する項目をたどれます。
        var screen = comparison.ForDisplay(left, right);
        var before = screen.Before.Values.Single();
        var after = screen.After.Values.Single();
        if (before.Depth != 2 || after.Depth != 1 || screen.GetCounterpart(before) != after ||
            before.DirectChange?.Change != comparison.Changes.Single() || after.DirectChange != before.DirectChange)
            throw new InvalidOperationException("Both fees should point to the same change.");

        return $"{before.DisplayPath} = {before.Text}\n{after.DisplayPath} = {after.Text}\n" +
            $"{before.DirectChange.Change.Kind} × {screen.ChangeCount}";
    }
}
