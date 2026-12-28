using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

public enum Verdict { Accepted, InvalidQuantity, InsufficientStock }

[GenerateInvariantFactory]
public sealed partial record Allocation
{
    [Range(0, 100)] public int Stock { get; }
    [Range(0, 100)] public int Others { get; }
    [Range(1, 100)] public int Current { get; }

    [Invariant(nameof(Others), nameof(Current), nameof(Stock))]
    private static bool Fits(int others, int current, int stock) => (long)others + current <= stock;

    public (Verdict Verdict, Allocation State) Replace(int requested)
    {
        if (TryCreate(Stock, Others, requested, out var next, out var errors))
            return (Verdict.Accepted, next);
        return (errors is [{ Code: nameof(Fits) }] ? Verdict.InsufficientStock : Verdict.InvalidQuantity, this);
    }
}
