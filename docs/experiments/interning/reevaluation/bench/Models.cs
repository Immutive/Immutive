using System.Runtime.CompilerServices;
using Immutive.Interning;

namespace Replay;

[Internable]
public sealed partial record Price(string Code, decimal Amount, double Reading);
[Internable]
public sealed partial record Item(string Label, Price Price);
[Internable]
public sealed partial record Route(string Host, bool Retry);
[Internable]
public sealed partial record Plan(int Key, int Limit, Route Route);

internal enum Arm { Off, Locked, Strong, Weak }

internal interface IScope<T>
{
    T Normalize(T input);
}

internal sealed class Generated<T>(InterningContext context) : IScope<T> where T : class, IInternable<T>
{
    public T Normalize(T input) => context.Intern(input);
}

// Same post-construction contract. Each type gets its own lock. Parents use
// identity only after the child has been canonicalized in the receiving scope.
internal sealed class Pool<T>(IEqualityComparer<T>? comparer = null) where T : class
{
    private readonly Lock gate = new();
    private readonly HashSet<T> members = new(comparer);

    public T Add(T input)
    {
        lock (gate)
        {
            if (members.TryGetValue(input, out var value)) return value;
            members.Add(input);
            return input;
        }
    }
}

internal sealed class Catalog : IScope<Item>
{
    private static bool Equal(Price? x, Price? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x is null || y is null || x.Code != y.Code ||
            BitConverter.DoubleToInt64Bits(x.Reading) != BitConverter.DoubleToInt64Bits(y.Reading)) return false;
        Span<int> a = stackalloc int[4], b = stackalloc int[4];
        decimal.GetBits(x.Amount, a);
        decimal.GetBits(y.Amount, b);
        return a.SequenceEqual(b);
    }

    private static int Hash(Price price)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(price.Amount, bits);
        return HashCode.Combine(price.Code, bits[0], bits[1], bits[2], bits[3],
            BitConverter.DoubleToInt64Bits(price.Reading));
    }

    private static readonly IEqualityComparer<Price> Prices = EqualityComparer<Price>.Create(Equal, Hash);
    private static readonly IEqualityComparer<Item> Items = EqualityComparer<Item>.Create(
        (x, y) => x?.Label == y?.Label && ReferenceEquals(x?.Price, y?.Price),
        x => HashCode.Combine(x.Label, RuntimeHelpers.GetHashCode(x.Price)));
    private readonly Pool<Price> prices = new(Prices);
    private readonly Pool<Item> items = new(Items);

    public Item Normalize(Item input)
    {
        var price = prices.Add(input.Price);
        return items.Add(ReferenceEquals(price, input.Price) ? input : new(input.Label, price));
    }
}

internal sealed class Configuration : IScope<Plan>
{
    private static readonly IEqualityComparer<Plan> Plans = EqualityComparer<Plan>.Create(
        (x, y) => x?.Key == y?.Key && x?.Limit == y?.Limit && ReferenceEquals(x?.Route, y?.Route),
        x => HashCode.Combine(x.Key, x.Limit, RuntimeHelpers.GetHashCode(x.Route)));
    private readonly Pool<Route> routes = new(); // string and bool have the required equality.
    private readonly Pool<Plan> plans = new(Plans);

    public Plan Normalize(Plan input)
    {
        var route = routes.Add(input.Route);
        return plans.Add(ReferenceEquals(route, input.Route) ? input : new(input.Key, input.Limit, route));
    }
}
