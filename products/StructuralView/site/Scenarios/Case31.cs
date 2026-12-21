// Input: New unit price | 変更後の単価
// Try: Change the unit price. Keep quantity visible on both sides, hide the new price, and hide cost on both sides. | 単価を変更します。数量は左右に表示し、単価は変更後だけ、原価は両側で隠します。変更の集計を比べてください。
using Immutive.StructuralView;

namespace Scenarios.Case31;

[GenerateStructureSchema("quotes")]
internal sealed record Quote(int Quantity, int UnitPrice, int Cost);

public static class Example
{
    public static string Run(int input)
    {
        var comparison = Quote.StructureSchema.Compare(new Quote(1, 100, 50), new Quote(2, input, 40));
        var fields = Quote.StructureFields;
        var left = new StructureStyle().WithMember(fields.Cost, new() { Hidden = true });
        var right = left.WithMember(fields.UnitPrice, new() { Hidden = true });
        var screen = comparison.ForDisplay(left, right);

        // A hidden counterpart still has an original value. Hiding a field only affects presentation.
        // 対応する表示項目を隠しても、比較した元の値を取得できます。
        var quantity = screen.Before.Values.Single(n => n.Name == nameof(Quote.Quantity));
        var price = screen.Before.Values.Single(n => n.Name == nameof(Quote.UnitPrice));
        var nextQuantity = screen.GetCounterpart(quantity);
        var nextPrice = screen.GetSourceNode(price, StructureSide.After);
        if (nextQuantity?.Text != "2" || screen.GetCounterpart(price) is not null ||
            !Equals(nextPrice?.Value, input) ||
            screen is not { ChangeCount: 3, PartiallyVisibleChangeCount: 1, HiddenChangeCount: 1 })
            throw new InvalidOperationException("Expected one visible, one partial and one hidden change.");

        return $"Quantity → {quantity.Text} to {nextQuantity.Text}\n" +
            $"UnitPrice → {price.Text} to hidden (source {nextPrice!.Value})\n" +
            $"Changes {screen.ChangeCount} · partial {screen.PartiallyVisibleChangeCount} · hidden {screen.HiddenChangeCount}";
    }
}
