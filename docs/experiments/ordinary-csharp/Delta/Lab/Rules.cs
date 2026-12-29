using System.Collections.Immutable;

// No attribute or runtime API. The example fixes the input schema only.
internal readonly record struct Line(int Price, int Days, bool Flag, int Memo);

internal static class Rules
{
    private static bool Matches(Line x) => x.Price >= 10_000 && x.Days > 0 && x.Flag;
    private static int Amount(Line x) { return x.Flag ? x.Price : 0; }

    public static int CountDirect(ImmutableList<Line> rows) =>
        rows.Count(x => x.Price >= 10_000 && x.Days > 0 && x.Flag);

    public static int CountHelper(ImmutableList<Line> rows) => rows.Count(Matches);

    public static int CountWhere(ImmutableList<Line> rows)
    {
        return rows.Where(x => x.Price >= 10_000).Where(x => x.Days > 0).Count(x => x.Flag);
    }

    public static int CountLoop(ImmutableList<Line> rows)
    {
        var n = 0;
        foreach (var item in rows)
        {
            if (!item.Flag) continue;
            if (item.Price >= 10_000 && item.Days > 0) n++;
        }
        return n;
    }

    public static int CountLoopHelper(ImmutableList<Line> rows)
    {
        var count = 0;
        foreach (var item in rows)
            if (Matches(item)) ++count;
        return count;
    }

    public static bool AnyDirect(ImmutableList<Line> rows) => rows.Any(x => Matches(x));

    public static bool AnyWhere(ImmutableList<Line> rows) => rows.Where(Matches).Any();

    public static bool AnyLoop(ImmutableList<Line> rows)
    {
        foreach (var item in rows)
            if (Matches(item)) return true;
        return false;
    }

    public static bool AllDirect(ImmutableList<Line> rows) => rows.All(x => x.Flag);

    public static bool AllLoop(ImmutableList<Line> rows)
    {
        foreach (var item in rows)
            if (!item.Flag) return false;
        return true;
    }

    public static int SumDirect(ImmutableList<Line> rows) => rows.Sum(x => x.Flag ? x.Price : 0);

    public static int SumWhere(ImmutableList<Line> rows) => rows.Where(x => x.Flag).Sum(x => x.Price);

    public static int SumHelper(ImmutableList<Line> rows) => rows.Select(Amount).Sum();

    public static int SumLoop(ImmutableList<Line> rows)
    {
        int total = 0;
        foreach (var item in rows)
        {
            if (item.Flag) total += item.Price;
        }
        return total;
    }

    public static int SumLoopHelper(ImmutableList<Line> rows)
    {
        int total = 0;
        foreach (var item in rows) total += Amount(item);
        return total;
    }

    public static int Product(ImmutableList<Line> rows) => rows.Sum(x => x.Days * x.Price);

    public static int CountFor(ImmutableList<Line> rows)
    {
        int matches = 0;
        for (int i = 0; i < rows.Count; ++i)
            if (Matches(rows[i])) matches++;
        return matches;
    }

    public static int SumFor(ImmutableList<Line> rows)
    {
        int amount = 0;
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Flag) amount += rows[i].Price;
        return amount;
    }

    public static bool AnyFor(ImmutableList<Line> rows)
    {
        for (int i = 0; i < rows.Count; i++)
            if (Matches(rows[i])) return true;
        return false;
    }

    // Deliberate counterexamples: these have to keep executing the original.
    public static bool Risk(ImmutableList<Line> rows) => rows.Any(x => x.Flag || 50 / x.Days > 0);

    public static int CheckedProduct(ImmutableList<Line> rows) => rows.Sum(x => checked(x.Price * x.Days));

    private static bool Current(Line item) => item.Days < Environment.TickCount;
    public static bool Clock(ImmutableList<Line> rows) => rows.Any(Current);

    public static int External(ImmutableList<Line> rows) => rows.Count(x => x.Price > Settings.Minimum);

    public static int Position(ImmutableList<Line> rows) => rows.Where((x, i) => x.Price > i).Count();

    public static int Alternate(ImmutableList<Line> rows)
    {
        int sum = 0;
        for (int i = 0; i < rows.Count; i += 2) sum += rows[i].Price;
        return sum;
    }

    public static int ByIndex(ImmutableList<Line> rows)
    {
        int sum = 0;
        for (int i = 0; i < rows.Count; ++i)
            if (rows[i].Price > i) sum++;
        return sum;
    }

    public static int Prefix(ImmutableList<Line> rows) => rows.TakeWhile(Matches).Sum(x => x.Price);
}

internal static class Settings
{
    public static int Minimum { get; set; }
}
