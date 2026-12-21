// <snippet invariantModel>
using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class DeliveryWindow
{
    public int Start { get; }
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool InOrder(int start, int end) => start <= end;
}
// </snippet>

internal static class Program
{
    public static void Main()
    {
        // <snippet invariantCreate>
        var window = DeliveryWindow.Create(10, 20);
        Console.WriteLine($"{window.Start}–{window.End}");

        if (!DeliveryWindow.TryCreate(30, 20, out var candidate, out var failures))
        {
            foreach (var failure in failures)
                Console.WriteLine($"{failure.Code}: {string.Join(", ", failure.Members)}");
        }
        // </snippet>

        if (candidate is not null || failures.Count != 1 ||
            !DeliveryWindow.TryCreate(20, 20, out var instant, out var none) ||
            instant.Start != instant.End || none.Count != 0)
            throw new InvalidOperationException("Check the inclusive boundary and the rejected result.");

        if (DeliveryWindow.TryCreate(30, window.End, out var updated, out var errors) ||
            updated is not null || errors is not [{ Code: "Order" }] || window is not { Start: 10, End: 20 })
            throw new InvalidOperationException("An invalid update must leave the original untouched.");

        try
        {
            DeliveryWindow.Create(30, 20);
            throw new InvalidOperationException("Expected Create to reject the reversed window.");
        }
        catch (InvariantException e) when (e.Violations.Single().Code == "Order") { }
    }
}
