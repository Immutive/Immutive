using System.Collections.Immutable;
using Immutive.Optimize;

static partial class Program
{
    static long Probe(ImmutableList<int> list) => list.Sum(value => (long)value);
    static int Checked(ImmutableList<int> list) => list.Sum(value => value);
    static bool AnyNegative(ImmutableList<int> list) => list.Any(v => v < 0);

    static void Policy()
    {
        var before = Optimization.Current;
        Equal(127L, Probe(ImmutableList.CreateRange(Enumerable.Repeat(1, 127))));
        Equal(before.Bypasses + 1, Optimization.Current.Bypasses);
        var rows = ImmutableList.CreateRange(Enumerable.Repeat(1, 128));
        for (int i = 0; i < 4; i++)
            Equal(127L + i, Probe(rows.SetItem(1, i)));
        Equal(before.Scans + 4, Optimization.Current.Scans);
        for (int i = 0; i < 8; i++) Equal(128L, Probe(rows));
        Equal(before.Bypasses + 9, Optimization.Current.Bypasses);
        Equal(128L, Probe(rows));
        Equal(128L, Probe(rows));
        var extended = rows.Add(1);
        Equal(129L, Probe(extended));
        Equal(128L, Probe(extended.RemoveAt(0)));
        Equal(before.Hits + 1, Optimization.Current.Hits);
        Equal(before.Updates + 2, Optimization.Current.Updates);
        GC.KeepAlive(extended);
        GC.KeepAlive(rows);

        var repeated = ImmutableList.CreateRange(Enumerable.Repeat(new Line(5, 8), 128));
        for (int round = 0; round < 2; round++)
        {
            Equal(8L, Highest(repeated));
            Equal(128, Positive(repeated));
            Equal(false, Found(repeated));
        }
        Equal(before.Hits + 4, Optimization.Current.Hits);
        GC.KeepAlive(repeated);
    }

    static void Boundaries()
    {
        var rows = ImmutableList.CreateRange(new int[256]);
        var first = rows.SetItem(0, int.MaxValue).SetItem(2, -1);
        Equal(int.MaxValue - 1, Checked(first));
        Throws<OverflowException>(() => Checked(first.Insert(1, 1)));
        Equal(int.MaxValue, Checked(first.Add(1)));
        var middle = rows.SetItem(0, int.MinValue).SetItem(1, 1).SetItem(2, -1);
        Equal(int.MinValue, Checked(middle));
        Throws<OverflowException>(() => Checked(middle.RemoveAt(1)));
        // Changing a non-decisive row can shift the witness. Removing it requires a new search.
        var found = rows.SetItem(19, -1).SetItem(240, -1);
        Equal(true, AnyNegative(found));
        var shift = found.Insert(19, 3);
        Equal(true, AnyNegative(shift));
        var later = shift.RemoveAt(20);
        Equal(true, AnyNegative(later));
        Equal(false, AnyNegative(later.SetItem(240, 0)));
    }
}
