using System.Collections.Immutable;
using System.Collections;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>Read-optimized immutable dictionary. Updates rebuild the frozen table.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueFrozenDictionary))]
public sealed class ValueFrozenDictionary<TKey, TValue> : IValueDictionary<TKey, TValue>,
    IEquatable<ValueFrozenDictionary<TKey, TValue>> where TKey : notnull
{
    private readonly FrozenDictionary<TKey, TValue> items;
    private HashCache hashCache;
    /// <summary>Gets the key equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer { get; }
    private ValueFrozenDictionary(FrozenDictionary<TKey, TValue> items, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
    { this.items = items; KeyComparer = keyComparer; ValueComparer = valueComparer; }
    internal static ValueFrozenDictionary<TKey, TValue> Snapshot(Dictionary<TKey, TValue> source, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        => new(source.ToFrozenDictionary(keyComparer), keyComparer, valueComparer);
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueFrozenDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items)
        : this(items, EqualityComparer<TKey>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>The key comparer must not be null. An omitted or null value comparer uses EqualityComparer&lt;TValue&gt;.Default; source policies are not inherited.</remarks>
    public ValueFrozenDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null)
    {
        KeyComparer = keyComparer ?? throw new ArgumentNullException(nameof(keyComparer));
        ValueComparer = valueComparer ?? EqualityComparer<TValue>.Default;
        this.items = new ValueHashDictionary<TKey, TValue>(items, KeyComparer, ValueComparer).ToFrozenDictionary(KeyComparer);
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueFrozenDictionary<TKey, TValue> Empty { get; } =
        new(Array.Empty<KeyValuePair<TKey, TValue>>());
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Enumerates keys in representation order.</summary>
    public IEnumerable<TKey> Keys => items.Keys;
    /// <summary>Enumerates values in representation order.</summary>
    public IEnumerable<TValue> Values => items.Values;
    /// <summary>Gets the value associated with the specified key; throws if absent.</summary>
    public TValue this[TKey key] => items[key];
    /// <summary>Tests whether the specified key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key) => items.ContainsKey(key);
    /// <summary>Attempts to retrieve the associated value using the key equality policy; returns false if absent.</summary>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => items.TryGetValue(key, out value);
    /// <summary>Returns a snapshot with the key/value association added; an existing key with a non-equal value throws.</summary>
    public ValueFrozenDictionary<TKey, TValue> Add(TKey key, TValue value)
    {
        if (items.TryGetValue(key, out var existing))
        {
            if (ValueComparer.Equals(existing, value)) return this;
            throw new ArgumentException("Conflicting values for the same key.", nameof(key));
        }
        return WithItem(key, value, adding: true);
    }
    /// <summary>Returns a snapshot with the association added or replaced.</summary>
    public ValueFrozenDictionary<TKey, TValue> SetItem(TKey key, TValue value)
    {
        bool found = items.TryGetValue(key, out var existing);
        return found && ValueComparer.Equals(existing!, value) ? this : WithItem(key, value, adding: !found);
    }

    private Dictionary<TKey, TValue> CopyEntries(int capacity)
    {
        var copy = new Dictionary<TKey, TValue>(capacity, KeyComparer);
        foreach (var pair in items) copy.Add(pair.Key, pair.Value);
        return copy;
    }

    private ValueFrozenDictionary<TKey, TValue> WithItem(TKey key, TValue value, bool adding)
    {
        var copy = CopyEntries(adding ? checked(Count + 1) : Count);
        copy[key] = value;
        return Snapshot(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns a snapshot without the specified key; a missing key is a no-op.</summary>
    public ValueFrozenDictionary<TKey, TValue> Remove(TKey key)
    {
        if (!items.ContainsKey(key)) return this;
        var copy = CopyEntries(Count);
        copy.Remove(key);
        return Snapshot(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueFrozenDictionary<TKey, TValue> Clear() => Count == 0 ? this : new(Array.Empty<KeyValuePair<TKey, TValue>>(), KeyComparer, ValueComparer);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Clear() => Clear();

#if NETSTANDARD2_0
    bool IReadOnlyDictionary<TKey, TValue>.TryGetValue(TKey key, out TValue value)
        => TryGetValue(key, out value!);
#endif

    // Standard immutable contracts are implemented on the concrete type so the
    // same API can run on runtimes without default interface implementations.
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => ValueCollectionExtensions.AddRange(this, pairs);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => ValueCollectionExtensions.SetItems(this, items);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => ValueCollectionExtensions.RemoveRange(this, keys);
    bool IImmutableDictionary<TKey, TValue>.Contains(KeyValuePair<TKey, TValue> pair)
        => TryGetValue(pair.Key, out var value) && ValueComparer.Equals(value, pair.Value);
    bool IImmutableDictionary<TKey, TValue>.TryGetKey(TKey equalKey, out TKey actualKey)
        => ImmutableLookupOperations.TryGetKey(this, equalKey, out actualKey);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => ((IValueDictionary<TKey, TValue>)this).Add(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => ((IValueDictionary<TKey, TValue>)this).AddRange(pairs);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => ((IValueDictionary<TKey, TValue>)this).SetItem(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => ((IValueDictionary<TKey, TValue>)this).SetItems(items);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => ((IValueDictionary<TKey, TValue>)this).Remove(key);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => ((IValueDictionary<TKey, TValue>)this).RemoveRange(keys);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => ((IValueDictionary<TKey, TValue>)this).Clear();

    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueFrozenDictionary<TKey, TValue>? other) => Equals((IValueDictionary<TKey, TValue>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueDictionary<TKey, TValue>? other)
    {
        if (other is not ValueFrozenDictionary<TKey, TValue> map) return ValueEquality.DictionaryEquals(this, other);
        if (Count != map.Count || !ReferenceEquals(KeyComparer, map.KeyComparer) ||
            !ReferenceEquals(ValueComparer, map.ValueComparer)) return false;
        if (ReferenceEquals(items, map.items)) return true;
        var comparer = ValueComparer;
        foreach (var pair in items)
            if (!map.items.TryGetValue(pair.Key, out var value) || !comparer.Equals(pair.Value, value))
                return false;
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueDictionary<TKey, TValue> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.DictionaryHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueFrozenDictionary<TKey, TValue>? left, ValueFrozenDictionary<TKey, TValue>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueFrozenDictionary<TKey, TValue>? left, ValueFrozenDictionary<TKey, TValue>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public FrozenDictionary<TKey, TValue>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)items).GetEnumerator();
}
