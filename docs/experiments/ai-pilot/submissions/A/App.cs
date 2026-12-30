using System.Collections.Immutable;

public static class App
{
    public static Reply<Order> Replace(Order before, ImmutableArray<int> lines, Func<Order, bool> save)
    {
        if (lines.IsDefaultOrEmpty || lines.Length > 100)
            return new(Status.Invalid, before);

        int remaining = before.Stock - before.Other;
        foreach (int units in lines)
        {
            if (units is < 1 or > 100 || units > remaining)
                return new(Status.Invalid, before);
            remaining -= units;
        }

        return Save(before, before with { Lines = lines }, save);
    }

    public static Reply<Factory> Apply(Factory before, bool selectA, Func<Factory, bool> save)
    {
        string? draft = selectA ? before.DraftA : before.DraftB;
        if (string.IsNullOrEmpty(draft))
            return new(Status.Invalid, before);

        int speed = 0;
        foreach (char digit in draft)
        {
            if (!char.IsAsciiDigit(digit))
                return new(Status.Invalid, before);
            speed = speed * 10 + (digit - '0');
            if (speed > 1000)
                return new(Status.Invalid, before);
        }
        if (speed == 0)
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
            return save(proposed) ? new(Status.Saved, proposed) : new(Status.Conflict, before);
        }
        catch (IOException)
        {
            return new(Status.Failed, before);
        }
    }
}
