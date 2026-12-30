using System.ComponentModel.DataAnnotations;
using Immutive.Immutability;
using Immutive.Invariants;

namespace Trial;

[Immutable, GenerateInvariantFactory]
internal sealed partial record Line
{
    [Range(1,100)] public int Units { get; }
    [Range(1,100)] public int Stock { get; }
    [Range(1,100)] public int Limit { get; }
    [Invariant(nameof(Units), nameof(Stock))]
    private static bool Enough(int units, int stock) => units <= stock;
    [Invariant(nameof(Units), nameof(Limit))]
    private static bool Within(int units, int limit) => units <= limit;
}

[Immutable, GenerateInvariantFactory]
internal sealed partial record Mixed
{
    [Range(0,100)] public int Units { get; }
    [Range(0,100)] public int Held { get; }
    [Range(0,100)] public int Stock { get; }
    [Invariant(nameof(Units))]
    private static bool Available(int units) => Observer.Read(units);
    [Invariant(nameof(Units), nameof(Held), nameof(Stock))]
    private static bool Enough(int units, int held, int stock) => checked(units + held) <= stock;
    [Invariant(nameof(Units), nameof(Stock))]
    private static bool Fits(int units, int stock) => units <= stock;
}

internal static class Observer
{
    internal static bool Open = true;
    internal static int Calls;
    internal static Action? Nested;
    internal static bool Read(int units)
    {
        Calls++;
        if (units == -99) throw new OperationCanceledException();
        Nested?.Invoke();
        return Open;
    }
}

[GenerateInvariantFactory]
internal sealed partial record Unmarked
{
    [Range(0,10)] public int A { get; }
    [Range(0,10)] public int B { get; }
    [Range(0,10)] public int C { get; }
}

[Immutable, GenerateInvariantFactory]
internal sealed partial record Exact
{
    [Range(0,10)] public int? A { get; }
    [Range(0,10)] public int B { get; }
    public decimal Price { get; }
    [Invariant(nameof(Price))]
    private static bool Scale(decimal price) => decimal.GetBits(price)[3] == 0;
}

// Artificial running cost. Each round discards the remainder before the next.
[Immutable, GenerateInvariantFactory]
internal sealed partial record Tariff
{
    [Range(0,1000000)] public int Initial { get; }
    [Range(0,1000000)] public int Minimum { get; }
    [Range(0,1000000)] public int Delivery { get; }
    [Invariant(nameof(Initial), nameof(Minimum))]
    private static bool Residual(int initial, int minimum) =>
        initial / 11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 /
        11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 /
        11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 / 11 * 10 >= minimum;
}
