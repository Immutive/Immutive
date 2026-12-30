using System.Collections.Immutable;
using Immutive.Optimize;

static partial class Program
{
    readonly record struct Line(int Units, long Cost);
    static int Total(ImmutableList<Line> x) => x.Sum(l => l.Units);
    static long Cost(ImmutableList<Line> x) => x.Sum(l => l.Cost);
    static long Wide(ImmutableList<Line> x) => x.Sum(l => (long)l.Units);

    static void Main()
    {
        var a = ImmutableList.CreateRange(Enumerable.Repeat(default(Line), 1024))
            .SetItem(0, new(int.MaxValue, long.MaxValue)).SetItem(2, new(-1, -1));
        Equal(0L, Optimization.Current.Updates);
        Equal(int.MaxValue - 1, Total(a));
        Equal(long.MaxValue - 1, Cost(a));
        var bad = a.SetItem(1, new(1, 1));
        Throws<OverflowException>(() => Total(bad));
        Throws<OverflowException>(() => Cost(bad));
        Equal(int.MaxValue - 1, Total(a));
        var b = a.SetItem(0, new(0, 0));
        Equal(-1, Total(b));
        Equal(-1L, Wide(b));
        var c = b.SetItem(2, new(int.MaxValue, 0));
        Equal((long)int.MaxValue, Wide(c));
        if (Optimization.Current.Updates == 0) throw new Exception("Missing automatic update");
        Fallback();
        Policy();
        Boundaries();
        Overloads();
        History();
        Branches();
        Lifetime();
        Console.WriteLine("PASS " + Optimization.Current);
    }

    static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected {expected}, received {actual}");
    }

    static void Throws<E>(Action run) where E : Exception
    {
        try { run(); }
        catch (E) { return; }
        throw new Exception($"Expected {typeof(E)}");
    }
}
