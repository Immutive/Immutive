using System.Runtime.CompilerServices;

namespace Interning;

static class Checks
{
    static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? test = null)
    {
        if (!ok) throw new InvalidOperationException(test);
    }

    // Independent syntax for small test inputs. No hashes, child identities, or production comparisons.
    static string Encode(Expression? x) => x is null ? "." : $"({x.Symbol}:{Encode(x.Left)}{Encode(x.Right)})";

    static string Encode(Setting s)
    {
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer);
        w.Write(s.Id);
        w.Write(s.Text?.Length ?? -1);
        if (s.Text != null) foreach (char c in s.Text) w.Write((ushort)c);
        w.Write(s.Amount);
        w.Write(s.Scale);
        w.Write(s.Factor);
        w.Write(s.Retry.HasValue);
        if (s.Retry is { } n) w.Write(n);
        return Convert.ToHexString(buffer.ToArray());
    }

    static void Leaves(InterningContext c)
    {
        Setting original = new(7, "Blue", 1.0m, +0f, +0d, null);
        Setting[] values = [
            original, new(7, new string("Blue"), 1.0m, 0, 0, null),
            original with { Id = -7 }, original with { Text = "blue" },
            original with { Text = null }, original with { Text = "" },
            original with { Text = "é" }, original with { Text = "e\u0301" },
            original with { Text = "\ud800" }, original with { Text = "\ud801" },
            original with { Amount = 1.00m }, original with { Amount = 0m },
            original with { Amount = new decimal(0, 0, 0, true, 0) },
            original with { Scale = -0f }, original with { Factor = -0d },
            original with { Scale = BitConverter.Int32BitsToSingle(0x7fc00001) },
            original with { Scale = BitConverter.Int32BitsToSingle(0x7fc00002) },
            original with { Factor = BitConverter.Int64BitsToDouble(0x7ff8000000000001) },
            original with { Factor = BitConverter.Int64BitsToDouble(0x7ff8000000000002) },
            original with { Retry = 0 }, original with { Retry = int.MinValue }
        ];
        Require(values[0] == values[3] && values[0].GetHashCode() == values[3].GetHashCode());
        var results = values.Select(c.Intern).ToArray();
        for (int i = 0; i < values.Length; i++)
        {
            Require(Encode(values[i]) == Encode(results[i]));
            for (int j = 0; j < values.Length; j++)
                Require((Encode(values[i]) == Encode(values[j])) == ReferenceEquals(results[i], results[j]));
        }
        Require(values[0] == values[3] && !ReferenceEquals(results[0], results[3]));
        var first = new Plain(7);
        var second = new Plain(7);
        Require(!first.Equals(second) && ReferenceEquals(c.Intern(first), c.Intern(second)));
        Require(!ReferenceEquals(c.Intern(first), c.Intern(new Expression(7))));
        Require(!ReferenceEquals(c.Intern(first), c.Intern(new Plain(8))));
    }

    static Expression Tree(int depth, int seed, bool share)
    {
        if (depth == 1) return new(seed);
        var child = Tree(depth - 1, seed, share);
        return new(depth, child, share ? child : Tree(depth - 1, seed, false));
    }

    static void Graphs(InterningContext c)
    {
        var other = InterningContext.CreateStrong();
        var table = new Dictionary<string,Expression>(StringComparer.Ordinal);
        void CheckTree(Expression? x, Expression? y)
        {
            if (x is null || y is null) { Require(x is null && y is null); return; }
            var key = Encode(x);
            Require(key == Encode(y));
            if (!table.TryAdd(key, y)) Require(ReferenceEquals(table[key], y));
            CheckTree(x.Left, y.Left);
            CheckTree(x.Right, y.Right);
        }
        foreach (int depth in new[] {1,3,5})
        for (int i = -5; i <= 5; ++i)
        {
            var raw = Tree(depth, i, false);
            var oldRight = raw.Right;
            var before = Encode(raw);
            var result = c.Intern(raw);
            CheckTree(raw, result);
            Require(Encode(raw) == before && ReferenceEquals(raw.Right, oldRight));
            var foreign = other.Intern(Tree(depth, i, true));
            CheckTree(foreign, c.Intern(foreign));
            Require(ReferenceEquals(c.Intern(result), result));
            CheckTree(raw, Expression.CreateInterned(c, raw.Symbol, foreign.Left, raw.Right));
            var left = new Expression(i, result, null);
            var right = new Expression(i, null, result);
            CheckTree(left, c.Intern(left));
            CheckTree(right, c.Intern(right));
        }
        Require(table.Count == table.Values.Distinct(ReferenceEqualityComparer.Instance).Count());
        var original = new Expression(101);
        var untouched = new Expression(102);
        Require(ReferenceEquals(c.Intern(original), original));
        var input = new Expression(103, new Expression(101), untouched);
        var rebuilt = c.Intern(input);
        Require(!ReferenceEquals(rebuilt, input) && ReferenceEquals(original, rebuilt.Left)
            && ReferenceEquals(untouched, rebuilt.Right) && !ReferenceEquals(input.Left, original));
        var deep = new Expression(999);
        for (int d = 0; d < 10_000; ++d) deep = new(d, deep, deep);
        Require(ReferenceEquals(c.Intern(deep), deep)); // O(vertices + edges), not tree expansion
        GC.KeepAlive(table);
    }

    static void Hits(InterningContext c)
    {
        var child = Expression.Bind(c, new Expression(77));
        var parent = Expression.Join(c, 42, child, child);
        var foreign = Expression.Bind(InterningContext.CreateStrong(), new Expression(77));
        Require(ReferenceEquals(parent.Value, Expression.Join(c, 42, foreign, child).Value));
        for (int i=0; i<500; i++) _ = Expression.Join(c, 42, child, child);
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (int i=0; i<10_000; i++)
            Require(ReferenceEquals(parent.Value, Expression.Join(c, 42, child, child).Value));
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Require(bytes == 0);
        GC.KeepAlive(parent);
    }

    public static void Main()
    {
        foreach (var context in new[] { InterningContext.CreateStrong(), InterningContext.CreateWeak() })
        {
            Leaves(context);
            Graphs(context);
            Hits(context);
        }
        Console.WriteLine("PASS Leaves, Graphs, Hits (strong and weak)");
    }
}
