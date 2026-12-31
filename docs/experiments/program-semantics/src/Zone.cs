using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Entry value of a zero-based parameter plus a mathematical offset. -1 denotes zero.</summary>
public readonly record struct Term(int Parameter, long Offset = 0)
{
    public static Term Constant(int value) => new(-1, value);
    internal long At(int[] values) => checked((Parameter < 0 ? 0L : values[Parameter]) + Offset);
    internal Term Shift(long delta) => new(Parameter, checked(Offset + delta));
    internal Term Substitute(Term[] values) => Parameter < 0 ? this : values[Parameter].Shift(Offset);
}

/// <summary>Left minus Right is at most Maximum. Index -1 is the constant zero.</summary>
public readonly record struct Bound(int Left, int Right, long Maximum);

/// <summary>Closed integer difference bounds. Column and row zero represent the constant zero.</summary>
internal sealed class Zone
{
    private readonly long[,] bounds;
    private int Size => bounds.GetLength(0);

    internal Zone(int parameters)
    {
        bounds = new long[parameters + 1, parameters + 1];
        for (int i = 0; i < Size; i++)
            for (int j = 0; j < Size; j++)
                bounds[i, j] = i == j ? 0 : (i == 0 ? 0L : int.MaxValue) - (j == 0 ? 0L : int.MinValue);
    }

    private Zone(long[,] closed) => bounds = closed;

    // Incremental closure after adding x_i - x_j <= c. A shortest path needs
    // the new edge at most once, unless it creates a negative cycle.
    internal Zone? Limit(Term left, Term right, long maximum = 0)
    {
        int i = left.Parameter + 1, j = right.Parameter + 1;
        long c = checked(maximum - left.Offset + right.Offset);
        if (bounds[i, j] <= c) return this;
        if (c < -bounds[j, i]) return null;
        var next = (long[,])bounds.Clone();
        for (int a = 0; a < Size; a++)
            for (int b = 0; b < Size; b++)
                next[a, b] = Math.Min(bounds[a, b], bounds[a, i] + c + bounds[j, b]);
        return new Zone(next);
    }

    internal Zone? Intersect(Zone other, Term[]? actual = null)
    {
        Zone? result = this;
        foreach (var bound in other.Constraints())
        {
            Term Replace(int index) => actual == null || index == -1 ? new(index) : actual[index];
            result = result.Limit(Replace(bound.Left), Replace(bound.Right), bound.Maximum);
            if (result == null) break;
        }
        return result;
    }

    internal IEnumerable<Bound> Constraints()
    {
        for (int i = 0; i < Size; i++)
            for (int j = 0; j < Size; j++)
                if (i != j) yield return new(i - 1, j - 1, bounds[i, j]);
    }

    internal bool Contains(int[] values) => Constraints().All(c =>
        new Term(c.Left).At(values) - new Term(c.Right).At(values) <= c.Maximum);

    internal (int Min, int Max) Range(Term t) =>
        (checked((int)(t.Offset - bounds[0, t.Parameter + 1])),
         checked((int)(t.Offset + bounds[t.Parameter + 1, 0])));

    internal Term Fold(Term t)
    {
        var (min, max) = Range(t);
        return min == max ? Term.Constant(min) : t;
    }

    // The upper bounds form one simultaneously feasible assignment by triangle inequality.
    internal ImmutableArray<int> Witness() =>
        [.. Enumerable.Range(1, Size - 1).Select(i => checked((int)bounds[i, 0]))];
}
