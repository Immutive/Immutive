using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.Purity;

// A bad quantity must not stop validation of the independent discount.
Check(200, 0, 100, 101, "RangeAttribute:Quantity", "RangeAttribute:Discount");
Check(int.MinValue, -1, 100, 10, "RangeAttribute:Quantity");
Check(200, 2, 100, 10);
Check(202, 2, 100, 10, "Unit:Amount,Quantity,Limit");

static void Check(int amount, int quantity, int limit, int discount, params string[] expected)
{
    var success = Order.TryCreate(amount, quantity, limit, discount, out var order, out var errors);
    var actual = errors.Select(e => e.Code + ":" + string.Join(",", e.Members)).ToArray();
    if (success != (expected.Length == 0) || success != (order != null) || !expected.SequenceEqual(actual))
        throw new InvalidOperationException($"Unexpected result for quantity {quantity}");
    Console.WriteLine(success ? "Accepted" : string.Join(" / ", actual));
}

[GenerateInvariantFactory]
public sealed partial class Order
{
    public int Amount { get; }
    [Range(1, 100)] public int Quantity { get; }
    public int Limit { get; }
    [Range(0, 100)] public int Discount { get; }

    // Compare the integer part of the unit price. Range owns nonpositive quantities.
    [Invariant(nameof(Amount), nameof(Quantity), nameof(Limit)), Pure]
    private static bool Unit(int amount, int quantity, int limit) =>
        quantity <= 0 || amount / quantity <= Math.Max(0, limit);
}
