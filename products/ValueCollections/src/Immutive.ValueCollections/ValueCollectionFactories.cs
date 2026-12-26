namespace Immutive.ValueCollections;

/// <summary>Collection-expression factories. The input span is copied; no backing storage escapes.</summary>
public static class ValueCollectionFactories
{
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueArray<T> CreateValueArray<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueArray<T>.Empty : ValueArray<T>.FromImmutable(System.Collections.Immutable.ImmutableArray.Create<T>(items), EqualityComparer<T>.Default);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueList<T> CreateValueList<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueList<T>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueStack<T> CreateValueStack<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueStack<T>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueQueue<T> CreateValueQueue<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueQueue<T>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueSet<T> CreateValueSet<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueSet<T>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueHashSet<T> CreateValueHashSet<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueHashSet<T>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueSortedSet<T> CreateValueSortedSet<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueSortedSet<T>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueFrozenSet<T> CreateValueFrozenSet<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueFrozenSet<T>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueDictionary<TKey, TValue> CreateValueDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull
        => items.IsEmpty ? ValueDictionary<TKey, TValue>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueHashDictionary<TKey, TValue> CreateValueHashDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull
        => items.IsEmpty ? ValueHashDictionary<TKey, TValue>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueSortedDictionary<TKey, TValue> CreateValueSortedDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull
        => items.IsEmpty ? ValueSortedDictionary<TKey, TValue>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueSortedArrayDictionary<TKey, TValue> CreateValueSortedArrayDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull
        => items.IsEmpty ? ValueSortedArrayDictionary<TKey, TValue>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueFrozenDictionary<TKey, TValue> CreateValueFrozenDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull
        => items.IsEmpty ? ValueFrozenDictionary<TKey, TValue>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static ValueOrderedDictionary<TKey, TValue> CreateValueOrderedDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull
        => items.IsEmpty ? ValueOrderedDictionary<TKey, TValue>.Empty : new(items.ToArray());
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValueList<T> CreateIValueList<T>(ReadOnlySpan<T> items) => CreateValueArray(items);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValueStack<T> CreateIValueStack<T>(ReadOnlySpan<T> items) => CreateValueStack(items);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValueQueue<T> CreateIValueQueue<T>(ReadOnlySpan<T> items) => CreateValueQueue(items);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValueSet<T> CreateIValueSet<T>(ReadOnlySpan<T> items) => CreateValueSet(items);
    /// <summary>Creates a sorted set snapshot from the supplied span with default ordering and equality policies.</summary>
    public static IValueSortedSet<T> CreateIValueSortedSet<T>(ReadOnlySpan<T> items) => CreateValueSortedSet(items);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValueDictionary<TKey, TValue> CreateIValueDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull => CreateValueDictionary(items);
    /// <summary>Creates a sorted dictionary snapshot from the supplied span with default ordering and equality policies.</summary>
    public static IValueSortedDictionary<TKey, TValue> CreateIValueSortedDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull => CreateValueSortedDictionary(items);
    /// <summary>Creates the target immutable snapshot from the supplied span with default policies.</summary>
    public static IValueOrderedDictionary<TKey, TValue> CreateIValueOrderedDictionary<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull => CreateValueOrderedDictionary(items);
}
