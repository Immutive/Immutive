using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Samples;
using Strict = Interning.InterningContext;

namespace GenericProbe;

internal enum Mode { None, Set, Locked, Concurrent, Generic, StrictPost, StrictPre, Bcl, Adaptive, ChildSet, ChildGeneric }

// Use exactly the same factory, validation and fields as #75 for every mode.
// The default Price.Equals compares only Code and Item has identity equality.
internal static class Exact
{
    internal static readonly IEqualityComparer<Price> Prices = EqualityComparer<Price>.Create(
        (x, y) => ReferenceEquals(x, y) || (x != null && y != null && x.Code == y.Code
            && BitConverter.DoubleToInt64Bits(x.Bias) == BitConverter.DoubleToInt64Bits(y.Bias)
            && SameAmount(x.Amount, y.Amount)), HashPrice);

    // Only for parents built from canonical children in this same strong scope.
    internal static readonly IEqualityComparer<Item> Parents = EqualityComparer<Item>.Create(
        (x, y) => ReferenceEquals(x, y) || (x != null && y != null && x.Label == y.Label
            && ReferenceEquals(x.Cost, y.Cost)),
        item => HashCode.Combine(item.Label, RuntimeHelpers.GetHashCode(item.Cost)));

    private static bool SameAmount(decimal x, decimal y)
    {
        Span<int> a = stackalloc int[4], b = stackalloc int[4];
        decimal.GetBits(x, a);
        decimal.GetBits(y, b);
        return a.SequenceEqual(b);
    }

    private static int HashPrice(Price value)
    {
        Span<int> x = stackalloc int[4];
        decimal.GetBits(value.Amount, x);
        return HashCode.Combine(value.Code, x[0], x[1], x[2], x[3], BitConverter.DoubleToInt64Bits(value.Bias));
    }
}

internal sealed class Pair<TChild, TParent> where TChild : class where TParent : class
{
    private readonly Mode mode;
    private readonly IEqualityComparer<TChild>? children;
    private readonly IEqualityComparer<TParent>? parents;
    private readonly InterningContext? context;
    private readonly HashSet<TChild>? childSet;
    private readonly HashSet<TParent>? parentSet;
    private readonly ConcurrentDictionary<TChild,TChild>? childMap;
    private readonly ConcurrentDictionary<TParent,TParent>? parentMap;
    private readonly Lock? gate;

    internal Pair(Mode mode, IEqualityComparer<TChild>? child = null, IEqualityComparer<TParent>? parent = null)
    {
        this.mode = mode;
        children = child;
        parents = parent;
        switch (mode)
        {
            case Mode.ChildGeneric:
            case Mode.Generic: context = new(); break;
            case Mode.ChildSet: childSet = new(children); break;
            case Mode.Set:
            case Mode.Locked:
                childSet = new(children);
                parentSet = new(parents);
                if (mode == Mode.Locked) gate = new();
                break;
            case Mode.Concurrent:
                childMap = new(children);
                parentMap = new(parents);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    internal TChild Child(TChild x) => Resolve(x, children, childSet, childMap);
    internal TParent Parent(TParent x) => mode is Mode.ChildSet or Mode.ChildGeneric
        ? x : Resolve(x, parents, parentSet, parentMap);

    private T Resolve<T>(T value, IEqualityComparer<T>? comparer, HashSet<T>? set,
        ConcurrentDictionary<T,T>? map) where T : class
    {
        switch (mode)
        {
            case Mode.ChildGeneric:
            case Mode.Generic: return context!.Intern(value, comparer);
            case Mode.Concurrent: return map!.GetOrAdd(value, value);
            case Mode.Locked: lock (gate!) return Lookup(set!, value);
            case Mode.ChildSet:
            case Mode.Set: return Lookup(set!, value);
            default: throw new InvalidOperationException();
        }
    }

    private static T Lookup<T>(HashSet<T> set, T value) where T : class
    {
        if (set.TryGetValue(value, out var winner)) return winner;
        set.Add(value);
        return value;
    }
}

internal sealed class Projection(Mode mode)
{
    private readonly Strict? strict = mode is Mode.StrictPost or Mode.StrictPre ? Strict.CreateStrong() : null;
    private readonly Pair<Price,Item>? pair = mode is Mode.None or Mode.StrictPre or Mode.StrictPost
        ? null : new(mode, Exact.Prices, Exact.Parents);

    internal Item[] Read(Format format, byte[] bytes) => Map(Wire.Decode(format, bytes));

    internal Item[] Map(Row[] rows)
    {
        var result = new Item[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i] ?? throw new InvalidDataException("Missing row");
            if (row.Scale is < 0 or > 28) throw new ArgumentOutOfRangeException(nameof(row.Scale));
            var amount = new decimal((int)Math.Abs((long)row.Units), 0, 0, row.Units < 0, (byte)row.Scale);
            var bias = BitConverter.Int64BitsToDouble(row.Bits);
            if (mode == Mode.StrictPre)
            {
                var price = Price.CreateInterned(strict!, row.Code, amount, bias);
                result[i] = Item.CreateInterned(strict!, row.Label, price);
                continue;
            }
            var cost = Price.Create(row.Code, amount, bias);
            if (pair != null) cost = pair.Child(cost);
            var item = Item.Create(row.Label, cost);
            result[i] = mode switch
            {
                Mode.None => item,
                Mode.StrictPost => strict!.Intern(item),
                _ => pair!.Parent(item)
            };
        }
        return result;
    }
}
