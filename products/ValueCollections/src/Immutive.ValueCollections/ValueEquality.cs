namespace Immutive.ValueCollections;

/// <summary>Shared equality and hash algorithms for implementations of the value collection contracts.</summary>
public static class ValueEquality
{
    private static IEqualityComparer<T> OrderedComparer<T>(IReadOnlyCollection<T> value)
        => (value as IValueSequence<T>)?.ElementComparer ?? EqualityComparer<T>.Default;

    /// <summary>Compares ordered contents and element comparer identity; callers must ensure matching semantic domains.</summary>
    public static bool OrderedEquals<T>(IReadOnlyCollection<T> left, IReadOnlyCollection<T>? right)
        => ReferenceEquals(left, right) || right is not null && left.Count == right.Count &&
            ReferenceEquals(OrderedComparer(left), OrderedComparer(right)) &&
            left.SequenceEqual(right, OrderedComparer(left));

    internal static HashCode StartOrderedHash<T>(int count, IEqualityComparer<T> comparer)
    {
        var hash = new HashCode();
        hash.Add(count);
        if (!ReferenceEquals(comparer, EqualityComparer<T>.Default))
            hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(comparer));
        return hash;
    }

    /// <summary>Computes the ordered content hash with comparer identity; does not cache it.</summary>
    public static int OrderedHash<T>(IReadOnlyCollection<T> items)
    {
        var comparer = OrderedComparer(items);
        var hash = StartOrderedHash(items.Count, comparer);
        // Passing an integer hash keeps null handling independent of the
        // framework's HashCode.Add(value, comparer) implementation.
        foreach (var item in items) hash.Add(item is null ? 0 : comparer.GetHashCode(item));
        return hash.ToHashCode();
    }

    /// <summary>Tests whether the sets contain equivalent elements under the applicable equality policy.</summary>
    public static bool SetEquals<T>(IValueSet<T> left, IValueSet<T>? right)
        => ReferenceEquals(left, right) || right is not null && left.Count == right.Count &&
            ReferenceEquals(left.ElementComparer, right.ElementComparer) && ContainsAll(left, right);

    private static bool ContainsAll<T>(IValueSet<T> left, IValueSet<T> right)
    {
        foreach (var item in left) if (!right.Contains(item)) return false;
        return true;
    }

    /// <summary>Computes the unordered set content hash with comparer identity; does not cache it.</summary>
    public static int SetHash<T>(IValueSet<T> items)
    {
        int sum = 0, xor = 0;
        foreach (var item in items)
        {
            int hash = item is null ? 0 : items.ElementComparer.GetHashCode(item);
            sum = unchecked(sum + hash);
            xor ^= hash;
        }
        int contentHash = HashCode.Combine(items.Count, sum, xor);
        return ReferenceEquals(items.ElementComparer, EqualityComparer<T>.Default) ? contentHash : HashCode.Combine(contentHash, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(items.ElementComparer));
    }

    /// <summary>Compares unordered associations using identical key and value comparer instances.</summary>
    public static bool DictionaryEquals<TKey, TValue>(IValueDictionary<TKey, TValue> left,
        IValueDictionary<TKey, TValue>? right) where TKey : notnull
    {
        if (ReferenceEquals(left, right)) return true;
        if (right is null || left.Count != right.Count || !ReferenceEquals(left.KeyComparer, right.KeyComparer) || !ReferenceEquals(left.ValueComparer, right.ValueComparer)) return false;
        foreach (var (key, value) in left)
            if (!right.TryGetValue(key, out var other) || !left.ValueComparer.Equals(value, other))
                return false;
        return true;
    }

    /// <summary>Computes the position-sensitive association hash with comparer identities; does not cache it.</summary>
    public static int OrderedDictionaryHash<TKey, TValue>(IValueOrderedDictionary<TKey, TValue> items) where TKey : notnull
    {
        var hash = new HashCode();
        hash.Add(items.Count);
        if (!ReferenceEquals(items.KeyComparer, EqualityComparer<TKey>.Default) || !ReferenceEquals(items.ValueComparer, EqualityComparer<TValue>.Default))
        {
            hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(items.KeyComparer));
            hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(items.ValueComparer));
        }
        foreach (var (key, value) in items)
        {
            hash.Add(key is null ? 0 : items.KeyComparer.GetHashCode(key));
            hash.Add(value is null ? 0 : items.ValueComparer.GetHashCode(value));
        }
        return hash.ToHashCode();
    }

    /// <summary>Compares ordered associations using identical key and value comparer instances.</summary>
    public static bool OrderedDictionaryEquals<TKey, TValue>(IValueOrderedDictionary<TKey, TValue> left,
        IValueOrderedDictionary<TKey, TValue>? right) where TKey : notnull
    {
        if (ReferenceEquals(left, right)) return true;
        if (right is null || left.Count != right.Count ||
            !ReferenceEquals(left.KeyComparer, right.KeyComparer) ||
            !ReferenceEquals(left.ValueComparer, right.ValueComparer)) return false;
        using var x = left.GetEnumerator();
        using var y = right.GetEnumerator();
        while (x.MoveNext())
        {
            if (!y.MoveNext() || !left.KeyComparer.Equals(x.Current.Key, y.Current.Key) ||
                !left.ValueComparer.Equals(x.Current.Value, y.Current.Value)) return false;
        }
        return !y.MoveNext();
    }

    /// <summary>Computes the unordered association hash with comparer identities; does not cache it.</summary>
    public static int DictionaryHash<TKey, TValue>(IValueDictionary<TKey, TValue> items) where TKey : notnull
    {
        int sum = 0, xor = 0;
        foreach (var (key, value) in items)
        {
            int hash = HashCode.Combine(items.KeyComparer.GetHashCode(key), value is null ? 0 : items.ValueComparer.GetHashCode(value));
            sum = unchecked(sum + hash);
            xor ^= hash;
        }
        int contentHash = HashCode.Combine(items.Count, sum, xor);
        if (ReferenceEquals(items.KeyComparer, EqualityComparer<TKey>.Default) && ReferenceEquals(items.ValueComparer, EqualityComparer<TValue>.Default)) return contentHash;
        return HashCode.Combine(contentHash, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(items.KeyComparer), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(items.ValueComparer));
    }
}
