using System.Collections.Immutable;

namespace Immutive.Updates;

/// <summary>Reuse row positions across independent drafts for one immutable collection.</summary>
/// <remarks>
/// Use one index per parent, on one thread. Rows, keys and key selection must be stable.
/// The first nonempty check or apply indexes every row. Changing the backing array
/// rebuilds the index. Only duplicate keys targeted by a draft reject that draft.
/// The index retains the last indexed array until it is replaced or cleared.
/// </remarks>
public sealed class RowIndex<TKey, T> where TKey : notnull where T : class
{
    internal const int Missing = -1, Duplicate = -2;
    private readonly Func<T, TKey> selectKey;
    private readonly IEqualityComparer<TKey>? comparer;
    private ImmutableArray<T> indexed;
    private Dictionary<TKey, int>? positions;
    private bool building;

    /// <summary>Use the same stable identity and equality for indexing and every draft.</summary>
    public RowIndex(Func<T, TKey> keySelector, IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        selectKey = keySelector;
        this.comparer = comparer;
    }

    /// <summary>Create an empty draft sharing only the index, never pending changes.</summary>
    public UpdateBatch<TKey, T, TUpdate> CreateBatch<TUpdate>() where TUpdate : struct, IUpdate<T> =>
        new(selectKey, comparer, this);

    /// <summary>Release the source and positions. Existing drafts keep their changes.</summary>
    public void Clear()
    {
        EnsureIdle();
        indexed = default;
        positions = null;
    }

    internal Dictionary<TKey, int> Positions(ImmutableArray<T> source)
    {
        EnsureIdle();
        if (indexed == source && positions is not null) return positions;
        building = true;
        try
        {
            // Publish only a complete scan, even if a selector or comparer throws.
            var next = new Dictionary<TKey, int>(source.Length, comparer);
            for (int i = 0; i < source.Length; i++)
            {
                var row = source[i] ?? throw new ArgumentException("A source row is null.", nameof(source));
                var key = selectKey(row);
                if (!next.TryAdd(key, i)) next[key] = Duplicate;
            }
            positions = next;
            indexed = source;
            return next;
        }
        finally { building = false; }
    }

    private void EnsureIdle()
    {
        if (building) throw new InvalidOperationException("Cannot re-enter a row index while building it.");
    }
}
