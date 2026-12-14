namespace Immutive.ValueCollections;

internal static class ImmutableLookupOperations
{
    internal static bool TryGetValue<T>(IValueSet<T> source, T equalValue, out T actualValue)
    {
        foreach (var candidate in source)
        {
            if (!source.ElementComparer.Equals(candidate, equalValue)) continue;
            actualValue = candidate;
            return true;
        }
        actualValue = equalValue;
        return false;
    }

    internal static bool TryGetKey<TKey, TValue>(IValueDictionary<TKey, TValue> source, TKey equalKey,
        out TKey actualKey) where TKey : notnull
        => TryGetKey(source.Keys, source.KeyComparer, equalKey, out actualKey);

    internal static bool TryGetKey<TKey, TValue>(IValueOrderedDictionary<TKey, TValue> source, TKey equalKey,
        out TKey actualKey) where TKey : notnull
        => TryGetKey(source.Keys, source.KeyComparer, equalKey, out actualKey);

    private static bool TryGetKey<TKey>(IEnumerable<TKey> keys, IEqualityComparer<TKey> comparer,
        TKey equalKey, out TKey actualKey) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(equalKey);
        foreach (var candidate in keys)
        {
            if (!comparer.Equals(candidate, equalKey)) continue;
            actualKey = candidate;
            return true;
        }
        actualKey = equalKey;
        return false;
    }
}
