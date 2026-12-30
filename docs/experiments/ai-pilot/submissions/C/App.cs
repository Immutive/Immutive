using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class Allocation
{
    [Range(1, 100)]
    public int Stock { get; }

    [Range(0, 100)]
    public int Other { get; }

    [Range(1, 10000)]
    public int Requested { get; }

    [Invariant(nameof(Stock), nameof(Other), nameof(Requested), Code = "Capacity")]
    private static bool Fits(int stock, int other, int requested) =>
        (long)other + requested <= stock;
}

[GenerateInvariantFactory]
public sealed partial class Rate
{
    [Range(1, 1000)]
    public int Speed { get; }
}

public static class App
{
    public static Reply<Order> Replace(Order before, ImmutableArray<int> lines, Func<Order, bool> save)
    {
        if (lines.IsDefaultOrEmpty || lines.Length > 100)
            return new(Status.Invalid, before);

        int requested = 0;
        foreach (int units in lines)
        {
            if (units is < 1 or > 100)
                return new(Status.Invalid, before);
            requested += units;
        }

        if (!Allocation.TryCreate(before.Stock, before.Other, requested, out _, out _))
            return new(Status.Invalid, before);

        return Save(before, before with { Lines = lines }, save);
    }

    public static Reply<Factory> Apply(Factory before, bool selectA, Func<Factory, bool> save)
    {
        string? draft = selectA ? before.DraftA : before.DraftB;
        if (string.IsNullOrEmpty(draft) || !draft.All(char.IsAsciiDigit) ||
            !int.TryParse(draft, NumberStyles.None, CultureInfo.InvariantCulture, out int speed) ||
            !Rate.TryCreate(speed, out _, out _))
            return new(Status.Invalid, before);

        var proposed = selectA
            ? before with { A = speed, DraftA = null }
            : before with { B = speed, DraftB = null };
        return Save(before, proposed, save);
    }

    private static Reply<T> Save<T>(T before, T proposed, Func<T, bool> save)
    {
        try
        {
            return save(proposed)
                ? new(Status.Saved, proposed)
                : new(Status.Conflict, before);
        }
        catch (IOException)
        {
            return new(Status.Failed, before);
        }
    }
}
