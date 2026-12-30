using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;
using Immutive.Purity;

[assembly: AssumePure(typeof(Math), nameof(Math.Sign), typeof(long))]
[assembly: AssumePure(typeof(Rates), nameof(Rates.Cost), typeof(int), typeof(int))]

[Immutable] sealed record Shallow(ImmutableArray<int[]> Rows);
[Immutable] sealed record View(IReadOnlyList<int> Items);
[Immutable] sealed record WithCache(int Size)
{
    public int? Cached;
}
[Immutable] sealed record Key(int Units, int Price);
[Immutable] sealed record Result(int[] Values);
[Immutable] sealed record Snapshot(ImmutableArray<int> Values);

static class Projection
{
    [Pure] public static long Cost(Key key) => key is null ? 0 : (long)key.Units * key.Price;
    [Pure] public static int Clock(int x) => DateTime.Now.Hour + x;
    [Pure] public static int Divide(int x) => 12 / x;
    [Pure] public static int Unknown(int x) => Math.Sign(x);
    [Pure] public static long Trusted(int x) => Rates.Cost(x, 3);
    [Pure] public static int[] Fresh(int x) => new[] { x };
}
