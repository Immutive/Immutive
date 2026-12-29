using System.Collections.Immutable;

internal readonly record struct Invoice(int Yen, int Days, bool Flag)
{
    public bool Late => Days > 0;
}

[Derive]
internal static partial class Review
{
    public static int Cases(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Yen >= 10_000 && x.Late && x.Flag);
}
