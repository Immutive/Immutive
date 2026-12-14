using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections.Tests;

// A consumer implementation, independent of the product's internal forwarding helpers.
internal sealed class ExternalOrderedMap<TKey, TValue>(IValueOrderedDictionary<TKey, TValue> inner)
    : IValueOrderedDictionary<TKey, TValue> where TKey : notnull
{
    public IEqualityComparer<TKey> KeyComparer => inner.KeyComparer;
    public IEqualityComparer<TValue> ValueComparer => inner.ValueComparer;
    public int Count => inner.Count;
    public IEnumerable<TKey> Keys => inner.Keys;
    public IEnumerable<TValue> Values => inner.Values;
    public TValue this[TKey key] => inner[key];
    public KeyValuePair<TKey, TValue> GetAt(int index) => inner.GetAt(index);
    public bool ContainsKey(TKey key) => inner.ContainsKey(key);
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => inner.TryGetValue(key, out value);
#if NETFRAMEWORK
    bool IReadOnlyDictionary<TKey, TValue>.TryGetValue(TKey key, out TValue value) => TryGetValue(key, out value!);
#endif
    public bool Contains(KeyValuePair<TKey, TValue> pair) => inner.Contains(pair);
    public bool TryGetKey(TKey equalKey, out TKey actualKey) => inner.TryGetKey(equalKey, out actualKey);
    public IValueOrderedDictionary<TKey, TValue> Add(TKey key, TValue value) => Wrap(inner.Add(key, value));
    public IValueOrderedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => Wrap(inner.AddRange(pairs));
    public IValueOrderedDictionary<TKey, TValue> Insert(int index, TKey key, TValue value) => Wrap(inner.Insert(index, key, value));
    public IValueOrderedDictionary<TKey, TValue> SetItem(TKey key, TValue value) => Wrap(inner.SetItem(key, value));
    public IValueOrderedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => Wrap(inner.SetItems(pairs));
    public IValueOrderedDictionary<TKey, TValue> Remove(TKey key) => Wrap(inner.Remove(key));
    public IValueOrderedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys) => Wrap(inner.RemoveRange(keys));
    public IValueOrderedDictionary<TKey, TValue> RemoveAt(int index) => Wrap(inner.RemoveAt(index));
    public IValueOrderedDictionary<TKey, TValue> Clear() => Wrap(inner.Clear());
    private IValueOrderedDictionary<TKey, TValue> Wrap(IValueOrderedDictionary<TKey, TValue> value)
        => ReferenceEquals(inner, value) ? this : new ExternalOrderedMap<TKey, TValue>(value);

    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => SetItems(pairs);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => Clear();

    public bool Equals(IValueOrderedDictionary<TKey, TValue>? other) => ValueEquality.OrderedDictionaryEquals(this, other);
    public override bool Equals(object? other) => other is IValueOrderedDictionary<TKey, TValue> map && Equals(map);
    public override int GetHashCode() => ValueEquality.OrderedDictionaryHash(this);
    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => inner.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
