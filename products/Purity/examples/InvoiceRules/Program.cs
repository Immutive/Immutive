using System;
using System.Collections.Immutable;
using System.Linq;
using Immutive.Purity;

ImmutableArray<Line> order = [new(3, 60), new(1, 40), new(2, 50)];
Console.WriteLine(string.Join(", ", Totals.Invoice(order, 1)));
Console.WriteLine(Totals.Invoice(default, 1).Length);

readonly record struct Line(int Count, int Price);

static class Totals
{
    [Pure]
    public static ImmutableArray<int> Invoice(ImmutableArray<Line> items, int minimum) =>
        Project(items, line => line.Count > minimum, line => line.Count * line.Price);

    static ImmutableArray<R> Project<T, R>(ImmutableArray<T> items, Func<T, bool> keep, Func<T, R> select) =>
        items.IsDefault ? ImmutableArray<R>.Empty : items.Where(keep).Select(select).ToImmutableArray();
}
