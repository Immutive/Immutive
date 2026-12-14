namespace Immutive.ValueCollections;

internal static class ImmutableOrderedDictionaryOperations
{
    internal static IValueOrderedDictionary<TKey, TValue> AddRange<TKey, TValue>(
        IValueOrderedDictionary<TKey, TValue> source, IEnumerable<KeyValuePair<TKey, TValue>> pairs) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(pairs);
        foreach (var (key, value) in pairs) source = source.Add(key, value);
        return source;
    }

    internal static IValueOrderedDictionary<TKey, TValue> SetItems<TKey, TValue>(
        IValueOrderedDictionary<TKey, TValue> source, IEnumerable<KeyValuePair<TKey, TValue>> items) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(items);
        foreach (var (key, value) in items) source = source.SetItem(key, value);
        return source;
    }

    internal static IValueOrderedDictionary<TKey, TValue> RemoveRange<TKey, TValue>(
        IValueOrderedDictionary<TKey, TValue> source, IEnumerable<TKey> keys) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (var key in keys) source = source.Remove(key);
        return source;
    }
}
