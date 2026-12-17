// Input: Delivery zone | 配送地域の番号
// Try: Check the Japanese fee label for this zone before reading a fee. See which key is missing and which name appears. | 送料を読む前に、この地域の日本語の項目名を検査します。不足した翻訳キーと代わりに表示される名前を確認します。
using System.Globalization;
using Immutive.StructuralView;

namespace Scenarios.Case33;

public static class Example
{
    public static string Run(int input)
    {
        // This example deliberately omits the zone-specific resource file.
        // この例では地域別のリソースファイルを意図的に省いています。
        var label = new StructureResourceKey(typeof(Example), $"Zone{input}_Fee");
        var schema = StructureSchema.Define<decimal>("delivery", b =>
            b.WithDisplayDefaults(new(), label).Scalar("Cost", fee => fee, label: label.GetString));

        var ja = CultureInfo.GetCultureInfo("ja");
        var missing = schema.GetMissingTranslations(ja).Single();
        if (!(missing == label)) throw new InvalidOperationException("Unexpected missing translation.");
        var screen = schema.Read(1200m).ForDisplay(new StructureStyle { UICulture = ja });
        var fee = screen.Values.Single();
        return $"Missing (ja)   {missing.Key}\nFallback   {fee.Name} = {fee.Text}";
    }
}
