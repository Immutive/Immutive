using System.Collections.Immutable;

namespace Immutive.ValueCollections;

/// <summary>Contiguous reads and eager projections without changing LINQ overload resolution.</summary>
public static class ValueBufferExtensions
{
    /// <summary>Returns a borrowed view for ValueArray, including empty arrays. Other lists are never materialized.</summary>
    public static bool TryGetSpan<T>(this IValueList<T> source, out ReadOnlySpan<T> span)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (source is ValueArray<T> array)
        {
            span = array.AsSpan();
            return true;
        }
        span = default;
        return false;
    }

    /// <summary>Projects once in source order. The result uses the specified or default destination policy.</summary>
    public static ValueArray<TResult> SelectToValueArray<T, TResult>(this IEnumerable<T> source,
        Func<T, TResult> selector, IEqualityComparer<TResult>? comparer = null)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (selector is null) throw new ArgumentNullException(nameof(selector));
        comparer ??= EqualityComparer<TResult>.Default;
        if (source is ValueArray<T> array)
        {
            var buffer = ImmutableArray.CreateBuilder<TResult>(array.Count);
            foreach (var item in array.AsSpan()) buffer.Add(selector(item));
            return ValueArray<TResult>.FromImmutable(buffer.MoveToImmutable(), comparer);
        }
        return new ValueArray<TResult>(source.Select(selector), comparer);
    }
}
