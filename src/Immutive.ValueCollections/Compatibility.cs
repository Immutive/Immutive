using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

// Keep runtime compatibility checks in one place. Explicit parameter names retain
// the public exception contract without requiring CallerArgumentExpression.
internal static class Guard
{
    internal static void NotNull([NotNull] object? value, string parameterName)
    {
        if (value is null) throw new ArgumentNullException(parameterName);
    }

    internal static void NotNegative(int value, string parameterName)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(parameterName, value, null);
    }

    internal static void NotGreaterThan(int value, int maximum, string parameterName)
    {
        if (value > maximum) throw new ArgumentOutOfRangeException(parameterName, value, null);
    }
}

internal static class CollectionCompatibility
{
    internal static bool TryGetCount<T>(IEnumerable<T> source, out int count)
    {
#if NET6_0_OR_GREATER
        return source.TryGetNonEnumeratedCount(out count);
#else
        // Never enumerate an unknown input merely to choose an initial capacity.
        if (source is ICollection<T> generic) { count = generic.Count; return true; }
        if (source is IReadOnlyCollection<T> readOnly) { count = readOnly.Count; return true; }
        if (source is ICollection nongeneric) { count = nongeneric.Count; return true; }
        count = 0;
        return false;
#endif
    }

#if NETSTANDARD2_0
    internal static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair,
        out TKey key, out TValue value)
    {
        key = pair.Key;
        value = pair.Value;
    }
#endif
}
