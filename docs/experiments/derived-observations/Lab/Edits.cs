using System.Collections.Immutable;
using Immutive.Purity;

// Opt into checking the edit too when compiling against Purity alpha.8 (#383).
// The query planner never assumes edits are pure. It receives their actual result.
internal static class Edits
{
#if PURITY8
    [Pure]
#endif
    public static Bill ClearFlag(Bill x) => x with { Flag = false };

#if PURITY8
    [Pure]
    public static ImmutableArray<Bill> ClearAll(ImmutableArray<Bill> rows) =>
        rows.IsDefaultOrEmpty ? ImmutableArray<Bill>.Empty :
        rows.Select(x => x with { Flag = false }).ToImmutableArray();

#if NEGATIVE
    [Pure]
    public static Bill HiddenInput(Bill x) => x with { Days = Environment.TickCount };
#endif

    internal static void Compare()
    {
        int edits = 0;
        for (int mask = 0; mask < 256; mask++)
        {
            var rows = Enumerable.Range(0, 8).Select(i => Checks.Invoice((mask >> i & 1) != 0 ? 7 : 3)).ToImmutableArray();
            var any = OrdersDerived.Hold.Capture(rows);
            var count = OrdersDerived.Cases.Capture(any.Rows);
            var next = ClearAll(rows);
            for (int i = 0; i < rows.Length; i++)
            {
                var value = ClearFlag(rows[i]);
                Checks.Require(value == next[i]);
                any = any.Set(i, value);
                count = count.Set(i, value);
                edits++;
            }
            Checks.Require(!any.Answer && count.Count == Orders.Cases(next) && Orders.Hold(rows) == (mask != 0));
        }
        Console.WriteLine($"Purity alpha.8: verified with and Select, {edits} single edits vs 256 materializations.");
    }
#endif
}
