using System.Collections.Immutable;
using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>SortedList-backed snapshot with compact sorted arrays and O(log n) lookup.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueSortedArrayDictionary))]
public sealed class ValueSortedArrayDictionary<TKey, TValue> : IValueSortedDictionary<TKey, TValue>,
    IEquatable<ValueSortedArrayDictionary<TKey, TValue>> where TKey : notnull
{
    private readonly SortedList<TKey, TValue> items;
    private HashCache hashCache;
    /// <summary>Gets the key equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer { get; }
    /// <summary>Gets the ordering comparer used by this storage; zero comparison must agree with key or element equality.</summary>
    public IComparer<TKey> OrderingComparer => items.Comparer;
    private ValueSortedArrayDictionary(SortedList<TKey, TValue> owned, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
    { items = owned; KeyComparer = keyComparer; ValueComparer = valueComparer; }
    // Tree traversal is already ordered. Distinct positions can still contain
    // equal keys when ordering and equality disagree, so validate both policies.
    internal static ValueSortedArrayDictionary<TKey, TValue> Snapshot(
        ImmutableSortedDictionary<TKey, TValue>.Builder items, IEqualityComparer<TKey> keyComparer)
    {
        var result = new SortedList<TKey, TValue>(items.Count, items.KeyComparer);
        // A tree with known comparison policies already enforces key uniqueness.
        HashSet<TKey>? seen = null;
        if (!Sorting<TKey>.HasKnownSemantics(items.KeyComparer, keyComparer))
        {
#if NET10_0_OR_GREATER
            seen = new HashSet<TKey>(items.Count, keyComparer);
#else
            seen = new HashSet<TKey>(keyComparer);
#endif
        }
        foreach (var pair in items)
        {
            if (seen is not null && !seen.Add(pair.Key))
                throw new ArgumentException("Equal keys must compare as zero.", nameof(items));
            result.Add(pair.Key, pair.Value);
        }
        return new(result, keyComparer, items.ValueComparer);
    }

    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueSortedArrayDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items) : this(items, Sorting<TKey>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>The ordering comparer must not be null. Omitted or null key/value comparers use their default equality comparers; source policies are not inherited.</remarks>
    public ValueSortedArrayDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items, IComparer<TKey> orderingComparer, IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
    {
        Guard.NotNull(items, nameof(items));
        Guard.NotNull(orderingComparer, nameof(orderingComparer));
        KeyComparer = keyComparer ?? EqualityComparer<TKey>.Default;
        ValueComparer = valueComparer ?? EqualityComparer<TValue>.Default;
        // One hash table to preserve first representatives and detect equal/nonzero
        // duplicates; sort unique pairs once and append in order (no array shifts).
        var capacity = CollectionCompatibility.TryGetCount(items, out var n) ? n : 0;
        var representatives = new Dictionary<TKey, KeyValuePair<TKey,TValue>>(capacity, KeyComparer);
        foreach (var pair in items)
        {
            if (representatives.TryGetValue(pair.Key, out var prior))
            {
                if (orderingComparer.Compare(pair.Key, prior.Key) != 0)
                    throw new ArgumentException("Equal keys must compare as zero.", nameof(items));
                if (!ValueComparer.Equals(pair.Value, prior.Value))
                    throw new ArgumentException("Conflicting values for the same key.", nameof(items));
            }
            else representatives.Add(pair.Key, pair);
        }
        var ordered = representatives.Values.ToArray();
        Array.Sort(ordered, (a,b) => orderingComparer.Compare(a.Key,b.Key));
        this.items = new SortedList<TKey,TValue>(ordered.Length, orderingComparer);
        for (int i = 0; i < ordered.Length; i++)
        {
            if (i > 0 && orderingComparer.Compare(ordered[i-1].Key, ordered[i].Key) == 0)
                throw new ArgumentException("Distinct keys must not compare as zero.", nameof(items));
            this.items.Add(ordered[i].Key, ordered[i].Value);
        }
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueSortedArrayDictionary<TKey, TValue> Empty { get; } = new(new SortedList<TKey, TValue>(Sorting<TKey>.Default), EqualityComparer<TKey>.Default, EqualityComparer<TValue>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Enumerates keys in representation order.</summary>
    public IEnumerable<TKey> Keys { get { foreach (var item in items) yield return item.Key; } }
    /// <summary>Enumerates values in representation order.</summary>
    public IEnumerable<TValue> Values { get { foreach (var item in items) yield return item.Value; } }
    /// <summary>Gets the value associated with the specified key; throws if absent.</summary>
    public TValue this[TKey key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
    /// <summary>Gets the key/value pair at the specified zero-based position.</summary>
    public KeyValuePair<TKey, TValue> GetAt(int index) => new(items.Keys[index], items.Values[index]);
    /// <summary>Tests whether the specified key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key)
    {
        int index = items.IndexOfKey(key);
        return index >= 0 && KeyComparer.Equals(key, items.Keys[index]);
    }
    /// <summary>Attempts to retrieve the associated value using the key equality policy; returns false if absent.</summary>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        int index = items.IndexOfKey(key);
        if (index >= 0 && KeyComparer.Equals(key, items.Keys[index]))
        { value = items.Values[index]; return true; }
        value = default; return false;
    }
    private void ValidateKey(TKey key)
    {
        int index = items.IndexOfKey(key);
        if (index >= 0) Sorting<TKey>.RequireSame(key, items.Keys[index], KeyComparer);
    }
    private SortedList<TKey, TValue> Clone() => new(items, OrderingComparer);
    /// <summary>Returns a snapshot with the key/value association added; an existing key with a non-equal value throws.</summary>
    public ValueSortedArrayDictionary<TKey, TValue> Add(TKey key, TValue value)
    {
        ValidateKey(key);
        if (TryGetValue(key, out var existing))
        {
            if (ValueComparer.Equals(existing, value)) return this;
            throw new ArgumentException("Conflicting values for the same key.", nameof(key));
        }
        var copy = Clone(); copy.Add(key, value); return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns a snapshot with the association added or replaced.</summary>
    public ValueSortedArrayDictionary<TKey, TValue> SetItem(TKey key, TValue value)
    {
        ValidateKey(key);
        if (TryGetValue(key, out var existing) && ValueComparer.Equals(existing, value)) return this;
        var copy = Clone(); copy[key] = value; return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns a snapshot without the specified key; a missing key is a no-op.</summary>
    public ValueSortedArrayDictionary<TKey, TValue> Remove(TKey key)
    {
        if (!ContainsKey(key)) return this;
        var copy = Clone(); copy.Remove(key); return new(copy, KeyComparer, ValueComparer);
    }
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueSortedArrayDictionary<TKey, TValue> Clear() => Count == 0 ? this : new(new SortedList<TKey, TValue>(OrderingComparer), KeyComparer, ValueComparer);
    IValueSortedDictionary<TKey, TValue> IValueSortedDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IValueSortedDictionary<TKey, TValue> IValueSortedDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs)
        => (IValueSortedDictionary<TKey, TValue>)ValueCollectionExtensions.AddRange(this, pairs);
    IValueSortedDictionary<TKey, TValue> IValueSortedDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IValueSortedDictionary<TKey, TValue> IValueSortedDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items)
        => (IValueSortedDictionary<TKey, TValue>)ValueCollectionExtensions.SetItems(this, items);
    IValueSortedDictionary<TKey, TValue> IValueSortedDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IValueSortedDictionary<TKey, TValue> IValueSortedDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys)
        => (IValueSortedDictionary<TKey, TValue>)ValueCollectionExtensions.RemoveRange(this, keys);
    IValueSortedDictionary<TKey, TValue> IValueSortedDictionary<TKey, TValue>.Clear() => Clear();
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
    public bool Equals(ValueSortedArrayDictionary<TKey, TValue>? other) => Equals((IValueDictionary<TKey, TValue>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueDictionary<TKey, TValue>? other)
    {
        if (other is not ValueSortedArrayDictionary<TKey, TValue> map || !ReferenceEquals(OrderingComparer, map.OrderingComparer))
            return ValueEquality.DictionaryEquals(this, other);
        if (Count != map.Count || !ReferenceEquals(KeyComparer, map.KeyComparer) ||
            !ReferenceEquals(ValueComparer, map.ValueComparer)) return false;
        if (ReferenceEquals(items, map.items)) return true;
        var order = OrderingComparer;
        var keys = KeyComparer;
        var values = ValueComparer;
        var leftKeys = items.Keys;
        var rightKeys = map.items.Keys;
        var leftValues = items.Values;
        var rightValues = map.items.Values;
        for (int i = 0; i < Count; i++)
        {
            if (order.Compare(leftKeys[i], rightKeys[i]) != 0 || !keys.Equals(leftKeys[i], rightKeys[i]) ||
                !values.Equals(leftValues[i], rightValues[i])) return false;
        }
        return true;
    }
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueDictionary<TKey, TValue> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.DictionaryHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueSortedArrayDictionary<TKey, TValue>? left, ValueSortedArrayDictionary<TKey, TValue>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueSortedArrayDictionary<TKey, TValue>? left, ValueSortedArrayDictionary<TKey, TValue>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
