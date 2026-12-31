using System.Collections.Immutable;
using LegacyOrders;

namespace Optics;

internal static class Inputs
{
    public const int Root = 900, Parent = 41, Leaf = 7, Other = 8;
    public static Address Target(int depth) =>
        new(Root, [.. Enumerable.Repeat(Parent, depth - 1), Leaf]);

    // The same child is reachable under another sibling at every level.
    // Storage order is independent of the target address and of display names.
    private static ImmutableArray<T> Pair<T>(T first, T second, bool reversed) =>
        reversed ? [second, first] : [first, second];

    public static Station Stations(int depth, bool reversed)
    {
        Station current = new(Leaf, "A", 3, []);
        for (int i = 0; i < depth; i++)
            current = new(Parent, "A", 2, Pair(current, current with { Id = Other, Slots = 2 }, reversed));
        return current with { Id = Root };
    }

    public static Folder Orders(int depth, bool reversed)
    {
        var first = new Line(Leaf, 12.5m, 3);
        var other = new Line(Other, 12.5m, 2);
        Folder current = new(Parent, "A", [], new Order("depot C", Pair(first, other, reversed)));
        for (int i = 1; i < depth; i++)
            current = new(Parent, "A", Pair(current, current with { Id = Other }, reversed), null);
        return current with { Id = Root };
    }

    public static bool Accept(Station x)
    {
        if (x.Slots < 1) return false;
        int sum = 0;
        foreach (var child in x.Children)
        {
            if (!Accept(child)) return false;
            sum = checked(sum + child.Slots);
        }
        return sum <= 6;
    }

    public static bool Accept(Folder x)
    {
        if (x.Order is Order order)
        {
            int sum = 0;
            foreach (var line in order.Parcels) sum = checked(sum + line.Quantity);
            return sum <= 6;
        }
        foreach (var child in x.Children)
            if (!Accept(child)) return false;
        return true;
    }
}
