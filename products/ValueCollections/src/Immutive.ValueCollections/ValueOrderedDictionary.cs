using System.Collections.Immutable;
using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>Immutable insertion-ordered map; both association and position are part of equality.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueOrderedDictionary))]
public sealed class ValueOrderedDictionary<TKey, TValue> : IValueOrderedDictionary<TKey, TValue>,
    IEquatable<ValueOrderedDictionary<TKey, TValue>> where TKey : notnull
{
    private readonly OrderedMap<TKey, TValue> items;
    private HashCache hashCache;
    /// <summary>Gets the key equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer { get; }
    private ValueOrderedDictionary(OrderedMap<TKey, TValue> owned, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
    { items = owned; KeyComparer = keyComparer; ValueComparer = valueComparer; }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueOrderedDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items)
        : this(items, EqualityComparer<TKey>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>The key comparer must not be null. An omitted or null value comparer uses EqualityComparer&lt;TValue&gt;.Default; source policies are not inherited.</remarks>
    public ValueOrderedDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null)
    {
        Guard.NotNull(items, nameof(items));
        KeyComparer = keyComparer ?? throw new ArgumentNullException(nameof(keyComparer));
        ValueComparer = valueComparer ?? EqualityComparer<TValue>.Default;
        this.items = new(KeyComparer, OrderedMap<TKey, TValue>.GetInitialCapacity(items));
        foreach (var (key, value) in items)
        {
            if (this.items.TryGetValue(key, out var existing))
            {
                if (!ValueComparer.Equals(existing, value))
                    throw new ArgumentException("Conflicting values for the same key.", nameof(items));
            }
            else this.items.Add(key, value);
        }
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueOrderedDictionary<TKey, TValue> Empty { get; } = new(new OrderedMap<TKey, TValue>(), EqualityComparer<TKey>.Default, EqualityComparer<TValue>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Enumerates keys in representation order.</summary>
    public IEnumerable<TKey> Keys => EnumerateKeys();
    /// <summary>Enumerates values in representation order.</summary>
    public IEnumerable<TValue> Values => EnumerateValues();
    private IEnumerable<TKey> EnumerateKeys() { foreach (var item in items) yield return item.Key; }
    private IEnumerable<TValue> EnumerateValues() { foreach (var item in items) yield return item.Value; }
    /// <summary>Gets the value associated with the specified key; throws if absent.</summary>
    public TValue this[TKey key] => items[key];
    /// <summary>Gets the key/value pair at the specified zero-based position.</summary>
    public KeyValuePair<TKey, TValue> GetAt(int index) => items.GetAt(index);
    /// <summary>Tests whether the specified key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key) => items.ContainsKey(key);
    /// <summary>Attempts to retrieve the associated value using the key equality policy; returns false if absent.</summary>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => items.TryGetValue(key, out value);
    internal OrderedMap<TKey, TValue> Clone() => items.Copy();
    internal static ValueOrderedDictionary<TKey, TValue> Snapshot(OrderedMap<TKey, TValue> source,
        IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        => new(source.Copy(), keyComparer, valueComparer);

    private OrderedMap<TKey, TValue> CopyForInsertion()
    {
        var copy = new OrderedMap<TKey, TValue>(KeyComparer, checked(Count + 1));
        foreach (var pair in items) copy.Add(pair.Key, pair.Value);
        return copy;
    }
    /// <summary>Returns a snapshot with the key/value association added; an existing key with a non-equal value throws.</summary>
    public ValueOrderedDictionary<TKey, TValue> Add(TKey key, TValue value)
    {
        if (items.TryGetValue(key, out var existing))
        {
            if (ValueComparer.Equals(existing, value)) return this;
            throw new ArgumentException("Conflicting values for the same key.", nameof(key));
        }
        var copy = CopyForInsertion(); copy.Add(key, value); return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Adds associations in input order; new keys append and conflicting values throw.</summary>
    public ValueOrderedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs)
    {
        Guard.NotNull(pairs, nameof(pairs));
        var copy = Clone();
        foreach (var (key, value) in pairs)
        {
            if (copy.TryGetValue(key, out var existing))
            {
                if (!ValueComparer.Equals(existing, value))
                    throw new ArgumentException("Conflicting values for the same key.", nameof(pairs));
            }
            else copy.Add(key, value);
        }
        return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns a snapshot with a new association inserted at the specified position.</summary>
    public ValueOrderedDictionary<TKey, TValue> Insert(int index, TKey key, TValue value)
    {
        var copy = CopyForInsertion(); copy.Insert(index, key, value); return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Replaces an association at its existing position, or appends a new key.</summary>
    public ValueOrderedDictionary<TKey, TValue> SetItem(TKey key, TValue value)
    {
        if (!items.TryGetValue(key, out var existing)) return Add(key, value);
        if (ValueComparer.Equals(existing, value)) return this;
        var copy = Clone(); copy[key] = value; return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Applies associations in input order, retaining existing positions and appending new keys.</summary>
    public ValueOrderedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items)
    {
        Guard.NotNull(items, nameof(items));
        var copy = Clone();
        foreach (var (key, value) in items)
            if (!copy.TryGetValue(key, out var existing) || !ValueComparer.Equals(existing, value)) copy[key] = value;
        return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns a snapshot without the specified key; a missing key is a no-op.</summary>
    public ValueOrderedDictionary<TKey, TValue> Remove(TKey key)
    {
        if (!items.ContainsKey(key)) return this;
        var copy = Clone(); copy.Remove(key); return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Removes supplied keys without reordering remaining entries; missing keys are ignored.</summary>
    public ValueOrderedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys)
    {
        Guard.NotNull(keys, nameof(keys));
        var copy = Clone();
        foreach (var key in keys) copy.Remove(key);
        return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns a snapshot with the entry at the specified zero-based index removed.</summary>
    public ValueOrderedDictionary<TKey, TValue> RemoveAt(int index)
    {
        var copy = Clone(); copy.RemoveAt(index); return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueOrderedDictionary<TKey, TValue> Clear() => Count == 0 ? this : new(Array.Empty<KeyValuePair<TKey, TValue>>(), KeyComparer, ValueComparer);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.Insert(int index, TKey key, TValue value) => Insert(index, key, value);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => SetItems(items);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.RemoveAt(int index) => RemoveAt(index);
    IValueOrderedDictionary<TKey, TValue> IValueOrderedDictionary<TKey, TValue>.Clear() => Clear();

#if NETSTANDARD2_0
    bool IReadOnlyDictionary<TKey, TValue>.TryGetValue(TKey key, out TValue value)
        => TryGetValue(key, out value!);
#endif

    // Standard immutable contracts are implemented on the concrete type so the
    // same API can run on runtimes without default interface implementations.
    bool IImmutableDictionary<TKey, TValue>.Contains(KeyValuePair<TKey, TValue> pair)
        => TryGetValue(pair.Key, out var value) && ValueComparer.Equals(value, pair.Value);
    bool IImmutableDictionary<TKey, TValue>.TryGetKey(TKey equalKey, out TKey actualKey)
        => ImmutableLookupOperations.TryGetKey(this, equalKey, out actualKey);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => ((IValueOrderedDictionary<TKey, TValue>)this).Add(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => ((IValueOrderedDictionary<TKey, TValue>)this).AddRange(pairs);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => ((IValueOrderedDictionary<TKey, TValue>)this).SetItem(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => ((IValueOrderedDictionary<TKey, TValue>)this).SetItems(items);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => ((IValueOrderedDictionary<TKey, TValue>)this).Remove(key);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => ((IValueOrderedDictionary<TKey, TValue>)this).RemoveRange(keys);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => ((IValueOrderedDictionary<TKey, TValue>)this).Clear();

    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueOrderedDictionary<TKey, TValue>? other) => Equals((IValueOrderedDictionary<TKey, TValue>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueOrderedDictionary<TKey, TValue>? other)
    {
        if (other is not ValueOrderedDictionary<TKey, TValue> map)
            return ValueEquality.OrderedDictionaryEquals(this, other);
        if (Count != map.Count || !ReferenceEquals(KeyComparer, map.KeyComparer) ||
            !ReferenceEquals(ValueComparer, map.ValueComparer)) return false;
        if (ReferenceEquals(items, map.items)) return true;
        var keys = KeyComparer;
        var values = ValueComparer;
        for (int i = 0; i < Count; i++)
        {
            var x = items.GetAt(i);
            var y = map.items.GetAt(i);
            if (!keys.Equals(x.Key, y.Key) || !values.Equals(x.Value, y.Value)) return false;
        }
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueOrderedDictionary<TKey, TValue> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.OrderedDictionaryHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueOrderedDictionary<TKey, TValue>? left, ValueOrderedDictionary<TKey, TValue>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueOrderedDictionary<TKey, TValue>? left, ValueOrderedDictionary<TKey, TValue>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public Enumerator GetEnumerator() => new(items);

    /// <summary>Enumerates entries in insertion order without exposing the backing storage type.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private OrderedMap<TKey, TValue>.Enumerator inner;
        internal Enumerator(OrderedMap<TKey, TValue> items) => inner = items.GetEnumerator();
        /// <summary>Gets the current entry.</summary>
        public KeyValuePair<TKey, TValue> Current => inner.Current;
        object IEnumerator.Current => inner.CurrentObject;
        /// <summary>Advances to the next entry in this immutable snapshot.</summary>
        public bool MoveNext() => inner.MoveNext();
        /// <summary>Releases the enumerator; no collection storage is owned by it.</summary>
        public void Dispose() => inner.Dispose();
        void IEnumerator.Reset() => inner.Reset();
    }

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
