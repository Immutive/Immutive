#if FACTORY
using Immutive.Immutability;
using Interning;

namespace Samples;

[Immutable] internal sealed partial class Price;
[Immutable] internal sealed partial class Item;

internal static class Program
{
    public static void Main()
    {
        var c = InterningContext.CreateStrong();
        var price = c.Intern(new Vendor.Supplier<Price>(Price.Create).Quote("GBP"));
        if (!ReferenceEquals(price, Price.CreateInterned(c, "GBP", 1m, 0)))
            throw new InvalidOperationException();
        Console.WriteLine("PASS factory without Invariants");
    }
}
#else
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

[GenerateInvariantFactory]
internal sealed partial class Quantity
{
    [Range(1, 10)] public int Count { get; }

    public static void Main()
    {
        if (Create(2).Count != 2 || TryCreate(-1, out _, out var errors) ||
            errors is not [{ Code: "RangeAttribute", Members: ["Count"] }])
            throw new InvalidOperationException();
        Console.WriteLine("PASS Invariants without Interning");
    }
}
#endif
