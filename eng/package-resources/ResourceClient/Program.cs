using System.Globalization;
using Immutive.StructuralView;
using ShippingModels;

if (typeof(Order).Assembly == typeof(Shipment).Assembly)
    throw new InvalidOperationException("親と配送モデルを別のアセンブリに配置してください。");
Check(Order.StructureSchema);
#if REFLECTION
Check(StructureSchema.From<Order>("order"));
#endif
Console.WriteLine("別アセンブリで定義した項目と列挙値の翻訳を確認しました。");

static void Check(StructureSchema<Order> schema)
{
    var missing = schema.GetMissingTranslations(CultureInfo.GetCultureInfo("ja"));
    var neutral = schema.GetMissingTranslations(CultureInfo.InvariantCulture);
    if (!missing.Select(k => k.Key).Order(StringComparer.Ordinal).SequenceEqual(["Service_Express", "Shipment_Method"]) ||
        missing.Any(k => k.ResourceType != typeof(Labels)) ||
        neutral.Count != 0)
        throw new InvalidOperationException($"翻訳不足が一致しません。日本語 [{string.Join(", ", missing.Select(k => k.Key))}] " +
                                            $"既定言語 [{string.Join(", ", neutral.Select(k => k.Key))}]");

    var before = new Order(new(3, Service.Standard));
    var after = new Order(new(4, Service.Express));
    var comparison = schema.Compare(before, after);
    if (comparison.Changes.Count() != 2) throw new InvalidOperationException("変更は個口数と配送方法の 2 件です。");

    // ja-JP では親の ja を使う。ja にない配送方法の見出しと速達の表記には既定言語を使う。
    Verify("ja-JP", "個口数", "通常配送");
    Verify("en-US", "Parcel count", "Standard delivery");
    Verify("ja-JP", "個口数", "通常配送");

    void Verify(string language, string quantity, string service)
    {
        var style = new StructureStyle
        {
            Culture = CultureInfo.InvariantCulture,
            UICulture = CultureInfo.GetCultureInfo(language)
        };
        var screen = comparison.ForDisplay(style);
        var old = screen.Before.Values.ToDictionary(node => node.Name, node => node.Text);
        var current = screen.After.Values.ToDictionary(node => node.Name, node => node.Text);
        if (old[quantity] != "3" || current[quantity] != "4" || old["Shipping method"] != service ||
            current["Shipping method"] != "Express delivery")
            throw new InvalidOperationException($"{language} の配送の表示が一致しません。");
    }
}

[GenerateStructureSchema("order")]
internal sealed record Order(Shipment Shipping);
