using Immutive.ValueCollections;

namespace Study;

public sealed class Values(IEnumerable<string> input) : IValueSequence<string>
{
#if NEXT
    private readonly List<string> items = new(input);
    public int Count => items.Count;
#else
    private readonly string[] items = input.ToArray();
    public int Count => items.Length;
#endif

    public IEqualityComparer<string> ElementComparer => StringComparer.OrdinalIgnoreCase;
    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)items).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    // Equality is restricted to this test type. IValueSequence does not define
    // a universal equivalence relation between lists, stacks, queues, etc.
    public override bool Equals(object? obj) =>
        obj is Values other && items.SequenceEqual(other.items, ElementComparer);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in items) hash.Add(item, ElementComparer);
        return hash.ToHashCode();
    }
}
