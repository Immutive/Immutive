// Input: Shipping fee increase | 送料の増額
// Try: Add this amount to 1,200. Compare Japanese and English labels, then switch only the number format. | 送料 1,200 にこの金額を加えます。日英の項目名を比べ、数値書式だけを変えた結果も確認します。
using System.Globalization;
using Immutive.StructuralView;

namespace Scenarios.Case32;

public static class Example
{
    public static string Run(int input)
    {
        var schema = StructureSchema.Define<decimal>("delivery", b =>
            b.Scalar("Cost", cost => cost, ui => ui.TwoLetterISOLanguageName == "ja" ? "送料" : "Shipping fee"));
        var comparison = schema.Compare(1200m, 1200m + input);

        string Show(string language, string format)
        {
            var screen = comparison.ForDisplay(new StructureStyle
            {
                UICulture = CultureInfo.GetCultureInfo(language),
                Culture = CultureInfo.GetCultureInfo(format),
                NumberFormat = "N2"
            });
            var fee = screen.After.Values.Single();
            return $"{language} / {format}   {fee.Name}   {screen.GetCounterpart(fee)!.Text} → {fee.Text}";
        }

        return string.Join("\n", Show("en-US", "en-US"), Show("ja-JP", "en-US"), Show("ja-JP", "de-DE"));
    }
}
