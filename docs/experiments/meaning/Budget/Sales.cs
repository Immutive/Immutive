// Signed amount in whole yen. The same projection must be used by all three queries.
internal readonly record struct Line(int Amount, bool Cancelled = false, int Memo = 0);

internal static partial class Sales
{
    private static int Net(Line x) => x.Cancelled ? 0 : x.Amount;

    [Plan]
    public static long Total(Shared<Line> rows) => rows.Sum(x => (long)Net(x));

    [Plan]
    public static int Largest(Shared<Line> rows) => rows.Max(x => Net(x));

    [Plan]
    public static bool Review(Shared<Line> rows, int limit) => Largest(rows) > limit;
}
