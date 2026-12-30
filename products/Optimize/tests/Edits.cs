using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Immutive.Optimize;

static partial class Program
{
    static int Sum(ImmutableList<int> x) => x.Sum();
    static double Mean(ImmutableList<Line> x) => x.Average(l => l.Units);
    static long Highest(ImmutableList<Line> x) => x.Max(l => l.Cost);
    static int Lowest(ImmutableList<Line> x) => x.Min(l => l.Units);
    static int Positive(ImmutableList<Line> x) => x.Count(l => l.Units > 0);
    static bool Found(ImmutableList<Line> x) => x.Any(l => l.Cost == 11L);
    static bool Allowed(ImmutableList<Line> x) => x.All(l => l.Units >= -7);

    static void History()
    {
        var rows = Enumerable.Repeat(new Line(0, 0), 256).ToList();
        var list = rows.ToImmutableList();
        var random = new Random(463);
        for (int step = 0; step < 2000; step++)
        {
            var value = new Line(random.Next(-8, 9), random.Next(-11, 12));
            int i = random.Next(rows.Count);
            switch (random.Next(8))
            {
                case 0: list = list.Add(value); rows.Add(value); break;
                case 1: list = list.Insert(i, value); rows.Insert(i, value); break;
                case 2 or 3 when rows.Count > 130: list = list.RemoveAt(i); rows.RemoveAt(i); break;
                case 4: list = list.SetItem(i, value).SetItem(0, default); rows[i] = value; rows[0] = default; break;
                case 5: list = list.Reverse(); rows.Reverse(); break;
                default: list = list.SetItem(i, value); rows[i] = value; break;
            }
            Equal(rows.Sum(l => l.Units), Total(list));
            Equal(rows.Sum(l => l.Cost), Cost(list));
            Equal(rows.Average(l => l.Units), Mean(list));
            Equal(rows.Max(l => l.Cost), Highest(list));
            Equal(rows.Min(l => l.Units), Lowest(list));
            Equal(rows.Count(l => l.Units > 0), Positive(list));
            Equal(rows.Any(l => l.Cost == 11L), Found(list));
            Equal(rows.All(l => l.Units >= -7), Allowed(list));
        }
        var empty = ImmutableList<Line>.Empty;
        Throws<InvalidOperationException>(() => Mean(empty));
        Throws<InvalidOperationException>(() => Highest(empty));
        Throws<InvalidOperationException>(() => Lowest(empty));
        Throws<ArgumentNullException>(() => Total(null!));
        Equal(true, Allowed(empty));
        Equal(false, Found(empty));
        Equal(0, Positive(empty));
        Equal(0, Total(empty));
    }

    // A rejected draft accumulates a second edit before both changes become visible.
    static void Branches()
    {
        var first = ImmutableList.CreateRange(new int[512]);
        Equal(0, Sum(first));
        var pending = first.SetItem(0, -1).SetItem(2, 135);
        var accepted = pending.SetItem(0, 5);
        Equal(140, Sum(accepted));
        var other = first.SetItem(2, 225);
        Equal(225, Sum(other));
        Equal(141, Sum(accepted.SetItem(0, 6)));
        Equal(0, Sum(first));
        Equal(140, Sum(accepted));
        Equal(225, Sum(other));
        Throws<ArgumentOutOfRangeException>(() => other.SetItem(-1, 0));
        Equal(225, Sum(other));
        var original = first.SetItem(0, int.MinValue);
        Equal(int.MinValue, Sum(original));
        Equal(int.MaxValue, Sum(original.SetItem(0, int.MaxValue)));
        Parallel.For(0, 256, i =>
        {
            var branch = accepted.SetItem(0, i);
            Equal(135 + i, Sum(branch));
            Equal(i, Sum(branch.RemoveAt(2)));
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference[] CloseSession()
    {
        var a = ImmutableList.CreateRange(new int[512]);
        Equal(0, Sum(a));
        var b = a.SetItem(0, 1);
        Equal(1, Sum(b));
        return [new WeakReference(a), new WeakReference(b)];
    }

    static void Lifetime()
    {
        var weak = CloseSession();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        foreach (var item in weak) Equal(false, item.IsAlive);
    }
}
