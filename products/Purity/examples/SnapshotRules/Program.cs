using System.Collections.Immutable;
using Immutive.Immutability;
using Immutive.Purity;

var line = new Line(300, 4);
var stock = new Stock(6);
ImmutableArray<int> quantities = [line.Quantity, 15];

Console.WriteLine($"Total: {line.Total()} cents");
Console.WriteLine($"In stock: {stock.HasEnough(line.Quantity)}");
Console.WriteLine($"Bulk order: {Orders.HasBulk(quantities, 10)}");
Console.WriteLine($"Limited quantity: {Orders.Limit(15, 1, 12)}");

if (Orders.HasBulk(default, 0) || Orders.HasBulk([], 0) || Orders.HasBulk(quantities, 15) ||
    Orders.Limit(15, 12, 1) != 0 || Orders.Limit(15, 7, 7) != 7)
    throw new InvalidOperationException("Unexpected result at a boundary");

[Immutable, Pure]
public sealed record Line(int Price, int Quantity)
{
    public long Total() => (long)Price * Quantity;
}

public readonly record struct Stock(int Available)
{
    [Pure] public bool HasEnough(int quantity) => Available >= quantity;
}

public static class Orders
{
    [Pure]
    public static bool HasBulk(ImmutableArray<int> quantities, int minimum) =>
        !quantities.IsDefault && quantities.Any(x => x > minimum);

    [Pure]
    public static int Limit(int requested, int min, int max) =>
        min <= max ? Math.Clamp(requested, min, max) : 0;
}
