using System.Collections.Immutable;

internal readonly record struct Invoice(int Yen, int Days, bool Flag);

[Derive]
internal static partial class Reports
{
    // Separate reports. Neither records row identities or the other report's bins.
    public static int Flagged(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Yen >= 10_000 && x.Flag);

    public static int Overdue(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Yen >= 20_000 && x.Days > 0);

    // Later questions.
    public static int Both(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Flag && x.Days > 0);

    public static int ExactlyOne(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Flag && x.Days <= 0 || !x.Flag && x.Days > 0);

    public static int OverTwoDays(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Flag && x.Days > 2);
}

[Derive]
internal static partial class Bands
{
    public static int Price(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Yen >= 10_000 && x.Yen >= 20_000);

    public static int Days(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Days > 0 && x.Days > 2);

    public static int SameBand(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x =>
            x.Yen < 10_000 && x.Days <= 0 ||
            x.Yen >= 10_000 && x.Yen < 20_000 && x.Days > 0 && x.Days <= 2 ||
            x.Yen >= 20_000 && x.Days > 2);
}
