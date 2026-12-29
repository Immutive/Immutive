using System.Collections.Immutable;

internal readonly record struct Invoice(int Yen, int Days, bool Flag)
{
    // Same property and call site, different definition.
    public bool Late => Days > 1;
}

[Derive]
internal static partial class Review
{
    public static int Cases(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Yen >= 10_000 && x.Late && x.Flag);

    public static int Rewritten(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Where(x => x.Flag).Count(x => x.Days >= 1 && 9_999 < x.Yen);

    public static int NoFlag(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Days > 0 && x.Yen >= 10_000);

    public static int Revised(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Yen >= 20_000 && x.Late);

    public static bool Two(ImmutableArray<Invoice> rows) =>
        !rows.IsDefault && rows.Count(x => x.Yen >= 20_000 && x.Late) >= 2;

    public static int WithCap(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Yen >= 10_000 && x.Days > 0 && x.Flag && x.Yen < 50_000);

    public static int Broader(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Days > 0 || x.Yen >= 10_000);

    public static bool AtLeastOne(ImmutableArray<Invoice> rows) =>
        !rows.IsDefault && rows.Any(x => x.Days > 0 && x.Yen >= 10_000);
}

#if NEGATIVE
#pragma warning disable PURE001, PURE002, PURE003, PURE005
internal readonly record struct UnsafeInvoice(int Days)
{
    public bool Late => Days > Environment.TickCount;
}
[Derive]
internal static partial class Suspect
{
    public static int Cases(ImmutableArray<UnsafeInvoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => x.Late);
}
[Derive]
internal static partial class VendorCall
{
    public static int Cases(ImmutableArray<Invoice> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => Math.Sign(x.Days) > 0);
}
#endif
