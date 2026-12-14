using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

/// <summary>Persistent sorted dictionary; sorting is not part of map identity.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueSortedDictionary))]
public sealed class ValueSortedDictionary<TKey, TValue> : IValueDictionary<TKey, TValue>,
    IEquatable<ValueSortedDictionary<TKey, TValue>> where TKey : notnull
{
    private readonly ImmutableSortedDictionary<TKey, TValue> items;
    private HashCache hashCache;
    /// <summary>Gets the key equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer { get; }
    /// <summary>Gets the value equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer => items.ValueComparer;
    /// <summary>Gets the ordering comparer used by this storage; zero comparison must agree with key or element equality.</summary>
    public IComparer<TKey> OrderingComparer => items.KeyComparer;
    private ValueSortedDictionary(ImmutableSortedDictionary<TKey, TValue> owned, IEqualityComparer<TKey> equality)
    { items = owned; KeyComparer = equality; }
    internal static ValueSortedDictionary<TKey, TValue> FromImmutable(ImmutableSortedDictionary<TKey, TValue> items, IEqualityComparer<TKey> equality) => new(items, equality);
    internal ImmutableSortedDictionary<TKey, TValue>.Builder CreateNativeBuilder() => items.ToBuilder();
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueSortedDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items) : this(items, Sorting<TKey>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>The ordering comparer must not be null. Omitted or null key/value comparers use their default equality comparers; source policies are not inherited.</remarks>
    public ValueSortedDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items, IComparer<TKey> orderingComparer, IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(orderingComparer);
        KeyComparer = keyComparer ?? EqualityComparer<TKey>.Default;
        var builder = ImmutableSortedDictionary.CreateBuilder<TKey, TValue>(orderingComparer, valueComparer ?? EqualityComparer<TValue>.Default);
        foreach (var pair in items)
        {
            if (builder.TryGetKey(pair.Key, out var existing)) Sorting<TKey>.RequireSame(pair.Key, existing, KeyComparer);
            builder.Add(pair.Key, pair.Value);
        }
        this.items = builder.ToImmutable();
    }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueSortedDictionary<TKey, TValue> Empty { get; } =
        new(ImmutableSortedDictionary.Create<TKey, TValue>(Sorting<TKey>.Default), EqualityComparer<TKey>.Default);
    /// <summary>Gets the number of elements or entries.</summary>
    public int Count => items.Count;
    /// <summary>Enumerates keys in representation order.</summary>
    public IEnumerable<TKey> Keys => items.Keys;
    /// <summary>Enumerates values in representation order.</summary>
    public IEnumerable<TValue> Values => items.Values;
    /// <summary>Gets the value associated with the specified key; throws if absent.</summary>
    public TValue this[TKey key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
    /// <summary>Tests whether the specified key is present under the key equality policy.</summary>
    public bool ContainsKey(TKey key) => items.TryGetKey(key, out var actual) && KeyComparer.Equals(key, actual);
    /// <summary>Attempts to retrieve the associated value using the key equality policy; returns false if absent.</summary>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (ContainsKey(key)) return items.TryGetValue(key, out value);
        value = default;
        return false;
    }
    private void ValidateKey(TKey key)
    {
        if (items.TryGetKey(key, out var actual)) Sorting<TKey>.RequireSame(key, actual, KeyComparer);
    }
    private ValueSortedDictionary<TKey, TValue> With(ImmutableSortedDictionary<TKey, TValue> next)
        => ReferenceEquals(items, next) ? this : new(next, KeyComparer);
    /// <summary>Returns a snapshot with the key/value association added; an existing key with a non-equal value throws.</summary>
    public ValueSortedDictionary<TKey, TValue> Add(TKey key, TValue value)
    {
        ValidateKey(key);
        return With(items.Add(key, value));
    }
    /// <summary>Returns a snapshot with the association added or replaced.</summary>
    public ValueSortedDictionary<TKey, TValue> SetItem(TKey key, TValue value)
    {
        ValidateKey(key);
        return With(items.SetItem(key, value));
    }
    /// <summary>Returns a snapshot without the specified key; a missing key is a no-op.</summary>
    public ValueSortedDictionary<TKey, TValue> Remove(TKey key) => ContainsKey(key) ? With(items.Remove(key)) : this;
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueSortedDictionary<TKey, TValue> Clear() => With(items.Clear());
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Clear() => Clear();
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueSortedDictionary<TKey, TValue>? other) => Equals((IValueDictionary<TKey, TValue>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueDictionary<TKey, TValue>? other) => ValueEquality.DictionaryEquals(this, other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueDictionary<TKey, TValue> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.DictionaryHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueSortedDictionary<TKey, TValue>? left, ValueSortedDictionary<TKey, TValue>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueSortedDictionary<TKey, TValue>? left, ValueSortedDictionary<TKey, TValue>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public ImmutableSortedDictionary<TKey, TValue>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)items).GetEnumerator();
}
