// Input: Whole units | 金額の整数部分
// Try: Compare prices ending in .10 and .20. Look for the note when both round to the same whole number, and follow the renamed path. | 整数部分が同じで小数部分が .10 と .20 の単価を比較します。丸めた表示が一致する場合の注記と、変更前後の表示名を確認します。
using System.Globalization;
using Immutive.StructuralView;

namespace Scenarios.Case37;

public static class Example
{
    public static string Run(int input)
    {
        var schema = StructureSchema.Define<decimal>("item", b => b.Scalar("Price", p => p));
        var comparison = schema.Compare(input + 0.10m, input + 0.20m);
        var style = new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture,
            UICulture = CultureInfo.InvariantCulture,
            NumberFormat = "F0",
            Labels = new()
            {
                Before = "Quote", After = "Invoice",
                PathTransitionFormat = "{0} {1} → {2} {3}",
                DisplayCollision = "Same rounded price"
            }
        };
        var raw = comparison.Changes.Single();
        var amount = new StructureItemStyle { Label = _ => "Estimate", UseDefaultFormat = false };
        var quote = style.WithPath(raw.Path, amount);
        var invoice = style.WithPath(raw.Path, amount with { Label = _ => "Final price" });
        return $"Price   {raw.Before!.Value} → {raw.After!.Value}\n" +
               comparison.ForDisplay(quote, invoice).RenderMarkdown();
    }
}
