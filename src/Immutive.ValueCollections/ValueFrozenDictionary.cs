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
        return new(items.Append(new KeyValuePair<TKey, TValue>(key, value)), KeyComparer, ValueComparer);
    }
    /// <summary>Returns a snapshot with the association added or replaced.</summary>
    public ValueFrozenDictionary<TKey, TValue> SetItem(TKey key, TValue value)
        => items.TryGetValue(key, out var existing) && ValueComparer.Equals(existing, value)
            ? this : new(new ValueHashDictionary<TKey, TValue>(items, KeyComparer, ValueComparer).SetItem(key, value), KeyComparer, ValueComparer);
    /// <summary>Returns a snapshot without the specified key; a missing key is a no-op.</summary>
    public ValueFrozenDictionary<TKey, TValue> Remove(TKey key)
        => items.ContainsKey(key) ? new(new ValueHashDictionary<TKey, TValue>(items, KeyComparer, ValueComparer).Remove(key), KeyComparer, ValueComparer) : this;
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueFrozenDictionary<TKey, TValue> Clear() => Count == 0 ? this : new(Array.Empty<KeyValuePair<TKey, TValue>>(), KeyComparer, ValueComparer);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Clear() => Clear();
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueFrozenDictionary<TKey, TValue>? other) => Equals((IValueDictionary<TKey, TValue>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueDictionary<TKey, TValue>? other) => ValueEquality.DictionaryEquals(this, other);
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
