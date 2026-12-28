using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.Updates;

namespace Shop;

[GenerateInvariantFactory]
public sealed partial class Price
{
    [Range(0, 100)] public int Gross { get; }
    [Range(0, 100)] public int Discount { get; }

    [Invariant(nameof(Gross), nameof(Discount), Code = "DiscountTooLarge")]
    private static bool ValidDiscount(int gross, int discount) => discount <= gross;
}

[GenerateInvariantFactory]
public sealed partial class Line
{
    public string Sku { get; }
    public Price Pricing { get; }
    [Range(1, 20)] public int Units { get; }

    [Invariant(nameof(Pricing), nameof(Units), Code = "OverBudget")]
    private static bool Fits(Price price, int units) =>
        (long)(price.Gross - price.Discount) * units <= 200;
}

[GenerateInvariantFactory]
public sealed partial class Inventory
{
    public string Location { get; }
    [Range(0, 100)] public int Available { get; }
}

[GenerateInvariantFactory]
public sealed partial class Order
{
    public string Number { get; }
    public Line Item { get; }
    public Inventory Stock { get; }
    public string? Note { get; }

    [Invariant(nameof(Item), nameof(Stock), Code = "OutOfStock")]
    private static bool Available(Line item, Inventory stock) => item.Units <= stock.Available;
}

public partial struct OrderChanges
{
    [GenerateUpdates]
    public static (int Price, int Discount, int Quantity, int Available, string? Memo) Read(Order order) =>
        (order.Item.Pricing.Gross, order.Item.Pricing.Discount, order.Item.Units, order.Stock.Available, order.Note);
}

// One optional change replaces a whole, already validated child.
internal partial struct ReplacePricing
{
    [GenerateUpdates]
    public static Price Tariff(Order order) => order.Item.Pricing;
}
