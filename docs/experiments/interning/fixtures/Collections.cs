using System.Runtime.CompilerServices;
using Immutive.ValueCollections;
using Interning;
using static Samples.Check;

namespace Samples;

// Closed adapters. The tests only use snapshots created from owned inputs.
internal static class Collections
{
    private static T Share<T>(InterningContext c, T value) where T : class, IValueList<string>
    {
        if (typeof(T) != typeof(ValueArray<string>) && typeof(T) != typeof(ValueList<string>))
            throw new NotSupportedException("Concrete representation required");
        var comparer = value.ElementComparer;
        if (!ReferenceEquals(comparer, StringComparer.Ordinal) &&
            !ReferenceEquals(comparer, StringComparer.OrdinalIgnoreCase) &&
            !ReferenceEquals(comparer, EqualityComparer<string>.Default)) throw new NotSupportedException("Unknown comparer");
        return c.GetOrAdd<T, TextKey<T>>(new(value));
    }

    private readonly struct TextKey<T>(T input) : IKey<T> where T : class, IValueList<string>
    {
        public int Hash
        {
            get
            {
                var hash = new HashCode();
                hash.Add(RuntimeHelpers.GetHashCode(input.ElementComparer));
                foreach (var item in input) hash.Add(item, StringComparer.Ordinal);
                return hash.ToHashCode();
            }
        }
        public bool Matches(T value) => ReferenceEquals(input.ElementComparer, value.ElementComparer) &&
            input.SequenceEqual(value, StringComparer.Ordinal);
        public T Build() => input;
    }

    private static ValueArray<Price> Share(InterningContext c, ValueArray<Price> input)
    {
        if (!ReferenceEquals(input.ElementComparer, EqualityComparer<Price>.Default))
            throw new NotSupportedException();
        var result = input;
        for (var i = 0; i < input.Count; i++)
        {
            var p = c.Intern(input[i]);
            if (!ReferenceEquals(input[i], p)) result = result.SetItem(i, p);
        }
        return c.GetOrAdd<ValueArray<Price>, Prices>(new(result));
    }

    private readonly struct Prices(ValueArray<Price> input) : IKey<ValueArray<Price>>
    {
        public int Hash
        {
            get
            {
                var hash = new HashCode();
                foreach (var p in input) hash.Add(RuntimeHelpers.GetHashCode(p));
                return hash.ToHashCode();
            }
        }
        public bool Matches(ValueArray<Price> value) => input.SequenceEqual(value, ReferenceEqualityComparer.Instance);
        public ValueArray<Price> Build() => input;
    }

    public static void Verify(InterningContext c)
    {
        var ci = StringComparer.OrdinalIgnoreCase;
        var a = Share(c, new ValueArray<string>(["a", "B"], ci));
        var b = Share(c, new ValueArray<string>(["A", "B"], ci));
        var list = Share(c, new ValueList<string>(["a", "B"], ci));
        That(a.Equals(b) && a.Equals(list) && !ReferenceEquals(a, b) && b[0] == "A");
        That(ReferenceEquals(list, Share(c, new ValueList<string>(["a", "B"], ci))));
        That(ReferenceEquals(a, Share(c, new ValueArray<string>(["a", "B"], ci))));
        That(!ReferenceEquals(a, Share(c, new ValueArray<string>(["B", "a"], ci))));
        That(!ReferenceEquals(a, Share(c, new ValueArray<string>(["a", "B"], StringComparer.Ordinal))));
        Throws<NotSupportedException>(() => Share<IValueList<string>>(c, a));
        Throws<NotSupportedException>(() => Share(c, new ValueArray<string>(["a"], StringComparer.CurrentCulture)));

        var usd = Price.CreateInterned(c, "USD", 1m, 0);
        var original = new ValueArray<Price>([Price.Create("USD", 1m, 0)]);
        var prices = Share(c, original);
        var precise = Share(c, new ValueArray<Price>([Price.Create("USD", 1.00m, 0)]));
        That(prices.Equals(precise) && !ReferenceEquals(prices, precise));
        That(ReferenceEquals(prices[0], usd) && !ReferenceEquals(original[0], usd));
        That(ReferenceEquals(prices, Share(c, original)));

        // Equal sets. Even identical *current* traversal need not predict traversal after update.
        var sparse = new ValueHashSet<string>(["A", "B", "C"]).Remove("A");
        var dense = new ValueHashSet<string>(["B", "C"]);
        That(sparse.Equals(dense) && sparse.SequenceEqual(dense));
        That(!sparse.Add("D").SequenceEqual(dense.Add("D")));
        var asc = new ValueSortedSet<string>(["a", "B"], ci, ci);
        var desc = new ValueSortedSet<string>(["A", "B"],
            Comparer<string>.Create((x, y) => ci.Compare(y, x)), ci);
        That(asc.Equals(desc) && !ReferenceEquals(asc.OrderingComparer, desc.OrderingComparer));
        That(asc.SequenceEqual(["a", "B"]) && desc.SequenceEqual(["B", "A"]));
    }
}
