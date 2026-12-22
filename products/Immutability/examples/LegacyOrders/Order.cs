using System.Collections.Immutable;

namespace LegacyOrders;

public sealed class Order(string depot, ImmutableArray<Line> parcels)
{
    private readonly string depotCode = depot;
    public ImmutableArray<Line> Parcels { get; } = parcels;
    public string ShippingLabel() => depotCode;
    public Order Replace(ImmutableArray<Line> rows) => new(depotCode, rows);
}

public sealed class Line
{
    public int Id { get; }
    public decimal Price { get; }
    public int Quantity { get; }
    public decimal Total => Price * Quantity;

    public Line(int id, decimal price, int quantity)
    {
        if (quantity < 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        (Id, Price, Quantity) = (id, price, quantity);
    }
}
