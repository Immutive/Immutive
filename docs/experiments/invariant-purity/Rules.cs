using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.Purity;

namespace Probe;

[GenerateInvariantFactory]
public sealed partial class Before
{
    public int Amount { get; }
    public int Price { get; }
    [Range(1, 100)] public int Quantity { get; }
    [Range(0, 100)] public int Discount { get; }

    [Invariant(nameof(Amount), nameof(Quantity)), Pure]
    private static bool Unit(int amount, int q) => amount / q <= 100;

    [Invariant(nameof(Price), nameof(Quantity)), Pure]
    private static bool Total(int price, int q) => checked(price * q) <= 10_000;
}

[GenerateInvariantFactory]
public sealed partial class After
{
    public int Amount { get; }
    public int Price { get; }
    [Range(1, 100)] public int Quantity { get; }
    [Range(0, 100)] public int Discount { get; }

    [Invariant(nameof(Amount), nameof(Quantity)), Pure]
    private static bool Unit(int amount, int q) => q <= 0 || amount / q <= 100;

    [Invariant(nameof(Price), nameof(Quantity)), Pure]
    private static bool Total(int price, int q) => checked((long)price * q) <= 10_000;

    [Pure]
    internal static bool Equivalent(int amount, int q) => (q > 0 ? amount / q : 0) <= 100;

    [Pure]
    internal static bool Wrapped(int price, int q) => unchecked(price * q) <= 10_000;
}
