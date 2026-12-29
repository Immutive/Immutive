using System.Collections.Immutable;
using Immutive.Purity;

[assembly: PureByDefault]

var original = Orders.Sample();
var adjusted = Orders.Adjust(original, 3);
Console.WriteLine("Original: " + string.Join(", ", original.Select(x => $"{x.Code}={x.Quantity}")));
Console.WriteLine("Adjusted: " + string.Join(", ", adjusted.Select(x => $"{x.Code}={x.Quantity}")));
Console.WriteLine($"Default input: {Orders.Adjust(default, 3).Length} lines");

public readonly record struct Line(string Code, int Quantity);

public static class Orders
{
    public static ImmutableArray<Line> Sample() =>
        ImmutableArray.Create(new Line("A", 2), new Line("B", 0), new Line("C", 4));

    public static ImmutableArray<Line> Adjust(ImmutableArray<Line> lines, int extra) =>
        lines.IsDefaultOrEmpty ? ImmutableArray<Line>.Empty :
        lines.Where(line => line.Quantity > 0)
             .Select(line => line with { Quantity = line.Quantity + extra })
             .ToImmutableArray();
}
