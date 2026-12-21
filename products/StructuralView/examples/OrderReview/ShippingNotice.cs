using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.StructuralView;

namespace OrderExample;

// The UI culture selects the label. The formatting culture sets the number separators.
// 送料の見出しは表示言語、金額の区切り文字は数値書式のカルチャで決まる。
[GenerateStructureSchema("shipping-notice")]
public sealed record ShippingNotice(
    [property: Display(Name = "Cost", Order = 2)]
    [property: StructureDisplayName(typeof(ShippingNotice), nameof(ShippingNotice.FeeName))]
    [property: DisplayFormat(DataFormatString = "{0:N2}")]
    decimal Cost,
    [property: Display(Name = "No.", Order = 3)]
    [property: StructureDisplayOrder(1)]
    string TrackingNumber)
{
    public static string FeeName(CultureInfo ui) =>
        ui.TwoLetterISOLanguageName == "ja" ? "送料" : "Shipping fee";
}
