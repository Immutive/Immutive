using System.Collections.Immutable;

internal readonly record struct Bill(int Yen, int Days, bool Flag, int Memo);

[Derive]
internal static partial class Orders
{
    private static bool NeedsReview(Bill x) => x.Yen >= 10_000 && x.Days > 0 && x.Flag;

    public static bool Hold(ImmutableArray<Bill> rows) =>
        !rows.IsDefault && rows.Any(x => NeedsReview(x));

    public static int Cases(ImmutableArray<Bill> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => NeedsReview(x));

    public static bool Unpaid(ImmutableArray<Bill> rows) =>
        !rows.IsDefault && rows.Any(x => x.Days > 0 && x.Yen >= 10_000);

    public static bool Large(ImmutableArray<Bill> rows) =>
        !rows.IsDefault && rows.Any(x => x.Yen >= 10_000);

    public static bool Expensive(ImmutableArray<Bill> rows) =>
        !rows.IsDefault && rows.Any(x => x.Yen >= 50_000);

    public static bool Escalate(ImmutableArray<Bill> rows) =>
        !rows.IsDefault && rows.Where(x => NeedsReview(x)).Count() >= 2;
}

internal readonly record struct Machine(int Heat, int Pressure, bool Online, int Room)
{
    public bool TooHot => Heat > 79;
}

[Derive]
internal static partial class Plant
{
    public static bool Stop(ImmutableArray<Machine> rows) =>
        !rows.IsDefault && rows.Any(x => x.Online && (x.TooHot || x.Pressure >= 12));

    public static bool Inspect(ImmutableArray<Machine> rows) =>
        !rows.IsDefault && rows.Any(x => x.Heat >= 60 && x.Heat < 80 && !x.Online);
}

// The scalar stage uses Derive's original generated read sets.
internal readonly record struct Desk(bool Paused, bool Hold, int Cases);

[Derive]
internal static partial class Notices
{
    public static bool Show(Desk d) => !d.Paused && d.Hold;
    public static int Badge(Desk d) => Show(d) ? d.Cases : 0;
    public static bool Team(Desk d) => Badge(d) >= 2;
}
