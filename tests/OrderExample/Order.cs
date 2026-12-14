using System.ComponentModel.DataAnnotations;
using System.Resources;

namespace OrderExample;

internal sealed record Order(
    [property: Display(Name = nameof(Labels.Delivery), ResourceType = typeof(Labels))]
    ShippingOptions Shipping,
    IReadOnlyList<Line> Lines);

internal sealed record ShippingOptions(
    [property: Display(Name = nameof(Labels.Fee), ResourceType = typeof(Labels))]
    [property: DisplayFormat(DataFormatString = "{0:N2}")]
    decimal Cost);

internal sealed record Line(int Id, decimal UnitPrice, int Quantity)
{
    public decimal Subtotal => UnitPrice * Quantity;
}

public static class Labels
{
    private static readonly ResourceManager Resources = new(typeof(Labels));

    public static string Delivery => Resources.GetString(nameof(Delivery))!;
    public static string Fee => Resources.GetString(nameof(Fee))!;
}

internal static class OrderCase
{
    internal static Order Before() => new(new(1200m), [new(7, 100m, 1), new(8, 25m, 1)]);
    internal static Order After() => new(new(1500.5m), [new(7, 50m, 2), new(8, 40m, 1)]);

    internal static readonly (string Language, string Format, string Separator,
        string Path, string Before, string After)[] ShippingExamples =
    [
        ("ja-JP", "ja-JP", "・", "配送・送料", "1,200.00", "1,500.50"),
        ("en-US", "en-US", " / ", "Delivery / Shipping fee", "1,200.00", "1,500.50"),
        ("ja-JP", "de-DE", "・", "配送・送料", "1.200,00", "1.500,50")
    ];
}
