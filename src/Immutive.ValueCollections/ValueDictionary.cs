using System.Collections;
using System.Collections.Immutable;

namespace Immutive.ValueCollections;

using System.Diagnostics.CodeAnalysis;

/// <summary>Persistent immutable hash dictionary; equality is unordered and updates share unchanged nodes.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ValueCollectionFactories), nameof(ValueCollectionFactories.CreateValueDictionary))]
public sealed class ValueDictionary<TKey, TValue> : IValueDictionary<TKey, TValue>,
    IEquatable<ValueDictionary<TKey, TValue>> where TKey : notnull
{
    private readonly ImmutableDictionary<TKey, TValue> items;
    private HashCache hashCache;
    private ValueDictionary(ImmutableDictionary<TKey, TValue> items) => this.items = items;
    internal static ValueDictionary<TKey, TValue> FromImmutable(ImmutableDictionary<TKey, TValue> items) => new(items);
    internal ImmutableDictionary<TKey, TValue>.Builder CreateNativeBuilder() => items.ToBuilder();
    /// <summary>Gets the key equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TKey> KeyComparer => items.KeyComparer;
    /// <summary>Gets the value equality comparer; its reference identity participates in value equality.</summary>
    public IEqualityComparer<TValue> ValueComparer => items.ValueComparer;
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    public ValueDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items)
        : this(items, EqualityComparer<TKey>.Default) { }
    /// <summary>Creates an immutable snapshot from the supplied input using the selected comparison policies; input objects are not deep-cloned.</summary>
    /// <remarks>The key comparer must not be null. An omitted or null value comparer uses EqualityComparer&lt;TValue&gt;.Default; source policies are not inherited.</remarks>
    public ValueDictionary(IEnumerable<KeyValuePair<TKey, TValue>> items, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue>? valueComparer = null)
        : this(ImmutableDictionary.Create<TKey, TValue>(keyComparer ?? throw new ArgumentNullException(nameof(keyComparer)), valueComparer ?? EqualityComparer<TValue>.Default).AddRange(items)) { }
    /// <summary>Gets the empty snapshot with default comparison policies.</summary>
    public static ValueDictionary<TKey, TValue> Empty { get; } = new(ImmutableDictionary<TKey, TValue>.Empty);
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
    public ValueDictionary<TKey, TValue> Add(TKey key, TValue value) => With(this.items.Add(key, value));
    /// <summary>Returns a snapshot with the association added or replaced.</summary>
    public ValueDictionary<TKey, TValue> SetItem(TKey key, TValue value) => With(this.items.SetItem(key, value));
    /// <summary>Returns a snapshot without the specified key; a missing key is a no-op.</summary>
    public ValueDictionary<TKey, TValue> Remove(TKey key) => With(this.items.Remove(key));
    private ValueDictionary<TKey, TValue> With(ImmutableDictionary<TKey, TValue> next) => ReferenceEquals(items, next) ? this : new(next);
    /// <summary>Returns a snapshot containing the original entries and the supplied entries; conflicting map values throw.</summary>
    public ValueDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> values) => With(items.AddRange(values));
    /// <summary>Returns a snapshot with the supplied key/value associations added or replaced.</summary>
    public ValueDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> values) => With(items.SetItems(values));
    /// <summary>Returns a snapshot with the specified range or keys removed.</summary>
    public ValueDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys) => With(items.RemoveRange(keys));
    /// <summary>Returns an empty snapshot that retains the current comparison policies.</summary>
    public ValueDictionary<TKey, TValue> Clear() => With(items.Clear());
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Clear() => Clear();
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(ValueDictionary<TKey, TValue>? other) => Equals((IValueDictionary<TKey, TValue>?)other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public bool Equals(IValueDictionary<TKey, TValue>? other) =>
        other is ValueDictionary<TKey, TValue> map && ReferenceEquals(items, map.items) || ValueEquality.DictionaryEquals(this, other);
    /// <summary>Tests value equality within the semantic collection domain, including comparer identity.</summary>
    public override bool Equals(object? obj) => obj is IValueDictionary<TKey, TValue> other && Equals(other);
    /// <summary>Returns the cached process-local content hash; equal values have equal hashes.</summary>
    public override int GetHashCode() => hashCache.TryGet(out int hash) ? hash : hashCache.Store(ValueEquality.DictionaryHash(this));
    /// <summary>Tests value equality of two snapshots, including null.</summary>
    public static bool operator ==(ValueDictionary<TKey, TValue>? left, ValueDictionary<TKey, TValue>? right) => object.Equals(left, right);
    /// <summary>Tests inequality of two snapshots, including null.</summary>
    public static bool operator !=(ValueDictionary<TKey, TValue>? left, ValueDictionary<TKey, TValue>? right) => !object.Equals(left, right);
    /// <summary>Returns an enumerator over this immutable snapshot in representation order.</summary>
    public ImmutableDictionary<TKey, TValue>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)items).GetEnumerator();
}
