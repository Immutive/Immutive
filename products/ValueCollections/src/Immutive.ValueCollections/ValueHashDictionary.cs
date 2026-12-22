using System.Collections.Immutable;
using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>Immutable snapshot backed by a privately owned hash table. Updates copy storage.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueHashDictionary))]
public sealed class ValueHashDictionary<TKey, TValue> : IValueDictionary<TKey, TValue>,
    IEquatable<ValueHashDictionary<TKey, TValue>> where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> items;
    private HashCache hashCache;
    /// <summary>Gets the key equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer { get; }
    private ValueHashDictionary(Dictionary<TKey, TValue> owned, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
    { items = owned; KeyComparer = keyComparer; ValueComparer = valueComparer; }
    internal Dictionary<TKey, TValue> CreateNativeBuilder() => Clone();
    internal static ValueHashDictionary<TKey, TValue> Snapshot(Dictionary<TKey, TValue> source, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer) =>
        new(new Dictionary<TKey, TValue>(source, keyComparer), keyComparer, valueComparer);

    /// <summary>Takes ownership of a dictionary without copying its entries and replaces the source variable with an empty dictionary using the same key comparer.</summary>
    /// <param name="source">The exclusively owned dictionary to transfer. The variable is empty after a successful transfer.</param>
    /// <param name="valueComparer">The value equality policy, or null to use the default policy.</param>
    /// <returns>A value dictionary that owns the transferred storage and retains the source's key comparer.</returns>
    /// <remarks>
    /// This operation takes O(1) time and additional storage and retains the source's allocated capacity.
    /// The caller must stop using every other alias or mutable view that can modify the transferred dictionary.
    /// Changing it after transfer violates snapshot immutability and can invalidate cached hash codes.
    /// Resetting one source variable does not establish exclusive ownership; the compiler and analyzer do not verify it.
    /// Keys, values, and comparers are not deep-cloned and must retain stable equality and hashing behavior.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public static ValueHashDictionary<TKey, TValue> UnsafeMoveFrom(ref Dictionary<TKey, TValue> source, IEqualityComparer<TValue>? valueComparer = null)
    {
        Guard.NotNull(source, nameof(source));
        var replacement = new Dictionary<TKey, TValue>(source.Comparer);
        var snapshot = new ValueHashDictionary<TKey, TValue>(source, source.Comparer, valueComparer ?? EqualityComparer<TValue>.Default);
        source = replacement;
        return snapshot;
    }

    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueHashDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items) : this(items, EqualityComparer<TKey>.Default, EqualityComparer<TValue>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>The key comparer must not be null. An omitted or null value comparer uses EqualityComparer&lt;TValue&gt;.Default; source policies are not inherited.</remarks>
    public ValueHashDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null)
    {
        KeyComparer = keyComparer ?? throw new ArgumentNullException(nameof(keyComparer));
        ValueComparer = valueComparer ?? EqualityComparer<TValue>.Default;
        Guard.NotNull(items, nameof(items));
        this.items = new(CollectionCompatibility.TryGetCount(items, out var count) ? count : 0, KeyComparer);
        foreach (var (key, value) in items)
        {
#if NET10_0_OR_GREATER
            if (this.items.TryAdd(key, value)) continue;
            if (!ValueComparer.Equals(this.items[key], value))
                throw new ArgumentException("Conflicting values for the same key.", nameof(items));
#else
            if (this.items.TryGetValue(key, out var existing))
            {
                if (!ValueComparer.Equals(existing, value))
                    throw new ArgumentException("Conflicting values for the same key.", nameof(items));
            }
            else this.items.Add(key, value);
#endif
        }
    }

    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueHashDictionary<TKey, TValue> Empty { get; } =
        new(new Dictionary<TKey, TValue>(EqualityComparer<TKey>.Default), EqualityComparer<TKey>.Default, EqualityComparer<TValue>.Default);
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
    /// <summary>Tests whether the specified key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key) => items.ContainsKey(key);
    /// <summary>Attempts to retrieve the associated value using the key equality policy; returns false if absent.</summary>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => items.TryGetValue(key, out value);

    /// <summary>Returns a snapshot with the key/value association added; an existing key with a non-equal value throws.</summary>
    public ValueHashDictionary<TKey, TValue> Add(TKey key, TValue value)
    {
        if (items.TryGetValue(key, out var existing))
        {
            if (ValueComparer.Equals(existing, value)) return this;
            throw new ArgumentException("Conflicting values for the same key.", nameof(key));
        }
        var copy = Clone();
        copy.Add(key, value);
        return new(copy, KeyComparer, ValueComparer);
    }

    /// <summary>Returns a snapshot with the association added or replaced.</summary>
    public ValueHashDictionary<TKey, TValue> SetItem(TKey key, TValue value)
    {
        if (items.TryGetValue(key, out var existing) &&
            ValueComparer.Equals(existing, value)) return this;
        var copy = Clone();
        copy[key] = value;
        return new(copy, KeyComparer, ValueComparer);
    }

    /// <summary>Returns a snapshot without the specified key; a missing key is a no-op.</summary>
    public ValueHashDictionary<TKey, TValue> Remove(TKey key)
    {
        if (!items.ContainsKey(key)) return this;
        var copy = Clone();
        copy.Remove(key);
        return new(copy, KeyComparer, ValueComparer);
    }

    private Dictionary<TKey, TValue> Clone() => new(items, KeyComparer);
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueHashDictionary<TKey, TValue> Clear() => ReferenceEquals(KeyComparer, EqualityComparer<TKey>.Default) && ReferenceEquals(ValueComparer, EqualityComparer<TValue>.Default) ? Empty : new(Array.Empty<KeyValuePair<TKey, TValue>>(), KeyComparer, ValueComparer);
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
    public bool Equals(ValueHashDictionary<TKey, TValue>? other) => Equals((IValueDictionary<TKey, TValue>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueDictionary<TKey, TValue>? other)
    {
        if (other is not ValueHashDictionary<TKey, TValue> map) return ValueEquality.DictionaryEquals(this, other);
        if (ReferenceEquals(this, map)) return true;
        if (Count != map.Count || !ReferenceEquals(KeyComparer, map.KeyComparer) ||
            !ReferenceEquals(ValueComparer, map.ValueComparer)) return false;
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
    public static bool operator ==(ValueHashDictionary<TKey, TValue>? left, ValueHashDictionary<TKey, TValue>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueHashDictionary<TKey, TValue>? left, ValueHashDictionary<TKey, TValue>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public Dictionary<TKey, TValue>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}
