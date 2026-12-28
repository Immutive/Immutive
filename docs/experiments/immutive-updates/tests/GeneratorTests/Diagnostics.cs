#if CHECK_DIAGNOSTICS
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.Updates;

namespace Shop;

// Every annotated line must fail with the indicated compiler diagnostic.
internal readonly partial struct ReadOnlyPatch
{
    [GenerateUpdates] public static int Count(Order x) => x.Item.Units; // UPD001
}

internal partial struct NoInput
{
    [GenerateUpdates] public static int Count() => 0; // UPD002
}

internal partial struct Many
{
    [GenerateUpdates] public static int Count(Order x) => x.Item.Units; // UPD003
}

internal partial struct Many
{
    [GenerateUpdates] public static int Stock(Order x) => x.Stock.Available; // UPD003
}

internal partial struct Computed
{
    [GenerateUpdates] public static int Twice(Order x) => x.Item.Units * 2; // UPD004
}

[GenerateInvariantFactory]
internal sealed partial class Optional
{
    public Price? Pricing { get; }
    [Range(1, 100)] public int Units { get; }
}

internal partial struct ThroughMissingChild
{
    [GenerateUpdates] public static int Amount(Optional x) => x.Pricing!.Gross; // UPD005
}

internal sealed record Unchecked(int Quantity);
internal partial struct Unvalidated
{
    [GenerateUpdates] public static int Count(Unchecked x) => x.Quantity; // UPD005
}

internal partial struct Duplicate
{
    [GenerateUpdates] public static (int X, int Y) Read(Order x) => (x.Item.Units, x.Item.Units); // UPD006
}

internal partial struct Overlap
{
    [GenerateUpdates] public static (Line Item, int Count) Read(Order x) => (x.Item, x.Item.Units); // UPD006
}

internal partial struct ReverseOverlap
{
    [GenerateUpdates] public static (int Count, Line Item) Read(Order x) => (x.Item.Units, x.Item); // UPD006
}

internal partial struct Widening
{
    [GenerateUpdates] public static long Count(Order x) => x.Item.Units; // UPD007
}

internal partial struct MissingNull
{
    [GenerateUpdates] public static string Memo(Order x) => x.Note!; // UPD007
}

internal partial struct Conflict
{
    public void ClearCount() { }
    [GenerateUpdates] public static int Count(Order x) => x.Item.Units; // UPD008
}

internal static class WrongArgument
{
    public static void Set(ref OrderChanges patch)
    {
        patch.SetPrice("10"); // CS1503
        var edits = new UpdateBatch<string, Order, OrderChanges>(o => o.Number);
        edits.Get("A").SetPrice(10); // CS1061
        edits.SetPrice("A", "10"); // CS1503
    }
}
#endif
