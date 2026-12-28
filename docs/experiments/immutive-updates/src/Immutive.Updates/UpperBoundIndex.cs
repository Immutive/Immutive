using System.Collections.Immutable;

namespace Immutive.Updates;

/// <summary>Find the original positions whose projected value exceeds a changing upper bound.</summary>
/// <remarks>
/// Build once per immutable backing array. Rows, projected values and their ordering must
/// remain stable. The index retains the source. A query describes the original values only.
/// Apply any pending overrides before deciding which rows violate a rule.
/// </remarks>
public sealed class UpperBoundIndex<T, TValue> where TValue : notnull, IComparable<TValue>
{
    private readonly ImmutableArray<T> source;
    private readonly TValue[] values;
    private readonly int[] positions;

    /// <summary>Project each row once and sort the values together with their original positions.</summary>
    public UpperBoundIndex(ImmutableArray<T> source, Func<T, TValue> select)
    {
        if (source.IsDefault) throw new ArgumentException("Use an initialized immutable array.", nameof(source));
        ArgumentNullException.ThrowIfNull(select);
        this.source = source;
        values = new TValue[source.Length];
        positions = new int[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            var value = select(source[i]);
            if (value is null) throw new ArgumentException("A projected value is null.", nameof(select));
            values[i] = value;
            positions[i] = i;
        }
        Array.Sort(values, positions);
    }

    /// <summary>Return a borrowed span of positions with values strictly greater than the bound.</summary>
    /// <remarks>Order is unspecified. The source must have the original backing array.</remarks>
    public ReadOnlySpan<int> Above(ImmutableArray<T> source, TValue bound)
    {
        if (source != this.source) throw new ArgumentException("Index belongs to a different array.", nameof(source));
        ArgumentNullException.ThrowIfNull(bound);
        if (values.Length == 0 || bound.CompareTo(values[^1]) >= 0) return [];
        if (bound.CompareTo(values[0]) < 0) return positions;
        int lo = 1, hi = values.Length - 1;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (bound.CompareTo(values[mid]) >= 0) lo = mid + 1;
            else hi = mid;
        }
        return positions.AsSpan(lo);
    }
}
