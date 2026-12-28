using System.Collections.Immutable;

namespace Immutive.Updates;

/// <summary>Stages typed changes by identity and atomically replaces existing immutable rows.</summary>
/// <remarks>
/// Keep one batch per editing session and parent. Keys and source rows must be immutable.
/// The selector must be pure and stable. Only targeted keys are checked for uniqueness.
/// Operations are synchronous and single-threaded. Clear the batch after accepting a result.
/// A standalone batch retains its last indexed source until cleared, emptied or re-indexed.
/// A shared RowIndex owns its source independently of the lifetime of each draft.
/// </remarks>
public sealed class UpdateBatch<TKey, T, TUpdate>
    where TKey : notnull
    where T : class
    where TUpdate : struct, IUpdate<T>
{
    private const int Missing = RowIndex<TKey, T>.Missing, Duplicate = RowIndex<TKey, T>.Duplicate;
    private sealed class Entry(TUpdate update)
    {
        public TUpdate Update = update;
        public int Index = Missing;
    }

    private readonly Func<T, TKey> selectKey;
    private readonly Dictionary<TKey, Entry> entries;
    private readonly RowIndex<TKey, T>? shared;
    private ImmutableArray<T> indexed;
    private bool evaluating;
    private int revision;

    /// <summary>Identify rows using a stable key and optional equality comparer.</summary>
    public UpdateBatch(Func<T, TKey> keySelector, IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        selectKey = keySelector;
        entries = new(comparer);
    }

    internal UpdateBatch(Func<T, TKey> keySelector, IEqualityComparer<TKey>? comparer, RowIndex<TKey, T> index)
        : this(keySelector, comparer) => shared = index;

    /// <summary>The number of distinct requested keys with non-empty updates.</summary>
    public int Count => entries.Count;

    /// <summary>Get a copy of the pending update. For an untouched key, return false and the empty value.</summary>
    public bool TryGet(TKey key, out TUpdate update)
    {
        if (entries.TryGetValue(key, out var entry))
        {
            update = entry.Update;
            return true;
        }
        update = default;
        return false;
    }

    /// <summary>Replace the key's entire update. An empty value removes it. Use generated field setters to merge fields.</summary>
    public void Set(TKey key, TUpdate update)
    {
        EnsureIdle();
        if (update.IsEmpty)
        {
            Remove(key);
            return;
        }
        revision++;
        if (entries.TryGetValue(key, out var existing)) existing.Update = update;
        else
        {
            entries.Add(key, new Entry(update));
            indexed = default;
        }
    }

    /// <summary>Discard all edits for one key.</summary>
    public bool Remove(TKey key)
    {
        EnsureIdle();
        var removed = entries.Remove(key);
        if (removed) revision++;
        if (entries.Count == 0) indexed = default;
        return removed;
    }

    /// <summary>Discard the draft and its local positions. A shared RowIndex remains available.</summary>
    public void Clear()
    {
        EnsureIdle();
        entries.Clear();
        revision++;
        indexed = default;
    }

    /// <summary>Fold each distinct pending edit into a copy of the initial state, without creating rows.</summary>
    /// <remarks>
    /// False means a missing or ambiguous target. The result then equals the seed.
    /// A successful fold does not imply valid edits. Still call Check or TryApply.
    /// </remarks>
    public bool TryFold<TState>(ImmutableArray<T> source, TState seed, out TState result)
        where TState : struct, IChangeFold<T, TUpdate>
    {
        var state = seed;
        foreach (var (original, edit) in ReadChanges(source))
        {
            if (original is null) { result = seed; return false; }
            state.Add(original, edit);
        }
        result = state;
        return true;
    }

    /// <summary>Read the original and final patch for each target. A missing or duplicate key has no original.</summary>
    /// <remarks>Unvalidated. Finish reading before modifying or evaluating the batch again.</remarks>
    public ChangeReader ReadChanges(ImmutableArray<T> source)
    {
        EnsureIdle();
        if (source.IsDefault) throw new ArgumentException("Use an initialized immutable array.", nameof(source));
        if (entries.Count != 0)
        {
            evaluating = true;
            try { Index(source); }
            finally { evaluating = false; }
        }
        return new ChangeReader(this, source);
    }

    /// <summary>An allocation-free view over a batch bound to one snapshot.</summary>
    public ref struct ChangeReader
    {
        private readonly UpdateBatch<TKey, T, TUpdate> owner;
        private readonly ImmutableArray<T> source;
        private readonly int revision;
        private Dictionary<TKey, Entry>.Enumerator enumerator;

        internal ChangeReader(UpdateBatch<TKey, T, TUpdate> batch, ImmutableArray<T> source)
        {
            owner = batch;
            this.source = source;
            revision = batch.revision;
            enumerator = batch.entries.GetEnumerator();
        }

        /// <summary>Iterate the bound changes without allocating.</summary>
        public readonly ChangeReader GetEnumerator() => this;

        /// <summary>The current source row, if uniquely identified, and a copy of its pending edit.</summary>
        public (T? Original, TUpdate Edit) Current { get; private set; }

        /// <summary>Original array position after a successful MoveNext, or null for an unresolved target.</summary>
        public readonly int? SourceIndex => enumerator.Current.Value?.Index is int i && i >= 0 ? i : null;

        /// <summary>Advance to the next edit. Rebinding or mutating the batch invalidates this reader.</summary>
        public bool MoveNext()
        {
            if (owner.revision != revision) throw new InvalidOperationException("Batch changed while reading edits.");
            if (!enumerator.MoveNext()) return false;
            var entry = enumerator.Current.Value;
            Current = (entry.Index < 0 ? null : source[entry.Index], entry.Update);
            return true;
        }
    }

    /// <summary>Check all requested rows and identities without copying the collection.</summary>
    /// <remarks>Changed row factories still run. Cross-row and parent rules belong to the aggregate.</remarks>
    public IReadOnlyList<UpdateProblem<TKey>> Check(ImmutableArray<T> source) =>
        Evaluate(source, false, out _);

    /// <summary>On success, return an updated array sharing untouched rows. On failure, return the original array.</summary>
    /// <remarks>Pending edits remain available after either outcome. No edits returns the original array.</remarks>
    public bool TryApply(ImmutableArray<T> source, out ImmutableArray<T> result,
        out IReadOnlyList<UpdateProblem<TKey>> problems)
    {
        problems = Evaluate(source, true, out result);
        return problems.Count == 0;
    }

    private IReadOnlyList<UpdateProblem<TKey>> Evaluate(ImmutableArray<T> source, bool apply,
        out ImmutableArray<T> result)
    {
        EnsureIdle();
        if (source.IsDefault) throw new ArgumentException("Use an initialized immutable array.", nameof(source));
        result = source;
        if (entries.Count == 0) return Array.Empty<UpdateProblem<TKey>>();

        evaluating = true;
        try
        {
            Index(source);
            List<UpdateProblem<TKey>>? errors = null;
            ImmutableArray<T>.Builder? rows = null;
            foreach (var (key, entry) in entries)
            {
                int i = entry.Index;
                if (i < 0)
                {
                    (errors ??= []).Add(new(key, i == Missing
                        ? UpdateProblemKind.MissingKey : UpdateProblemKind.DuplicateKey));
                    continue;
                }
                var previous = source[i];
                var update = entry.Update;
                if (!update.TryApply(previous, out var replacement, out var failure))
                {
                    if (failure is null || replacement is not null)
                        throw new InvalidOperationException("A rejected update must return null and a failure.");
                    (errors ??= []).Add(new(key, UpdateProblemKind.Invalid, failure));
                }
                else if (replacement is null || failure is not null)
                    throw new InvalidOperationException("A successful update must return a model and no failure.");
                else if (!entries.Comparer.Equals(key, selectKey(replacement)))
                    (errors ??= []).Add(new(key, UpdateProblemKind.KeyChanged));
                else if (apply && errors is null && !ReferenceEquals(previous, replacement))
                {
                    if (entries.Count == 1) result = source.SetItem(i, replacement);
                    else (rows ??= source.ToBuilder())[i] = replacement;
                }
            }
            if (errors is not null) return errors.AsReadOnly();
            if (rows is not null) result = rows.MoveToImmutable();
            return Array.Empty<UpdateProblem<TKey>>();
        }
        finally { evaluating = false; }
    }

    private void Index(ImmutableArray<T> source)
    {
        revision++;
        if (shared is not null)
        {
            var positions = shared.Positions(source);
            foreach (var (key, entry) in entries)
                entry.Index = positions.GetValueOrDefault(key, Missing);
            return;
        }
        // ImmutableArray equality compares backing storage. A sort, reload, or new
        // source must rebind every pending key. Do not cache an interrupted scan.
        if (indexed == source) return;
        indexed = default;
        // Avoid hashing every source key for the common one-row draft. A second
        // matching key still invalidates the edit, so the scan must reach the end.
        if (entries.Count == 1)
        {
            using var iterator = entries.GetEnumerator();
            iterator.MoveNext();
            var (wanted, entry) = iterator.Current;
            int match = Missing;
            var comparer = entries.Comparer;
            for (int i = 0; i < source.Length; ++i)
            {
                if (source[i] is null) throw new ArgumentException("A source row is null.", nameof(source));
                var key = selectKey(source[i]);
                ArgumentNullException.ThrowIfNull(key);
                if (comparer.Equals(wanted, key))
                    match = match == Missing ? i : Duplicate;
            }
            entry.Index = match;
            indexed = source;
            return;
        }

        foreach (var entry in entries.Values) entry.Index = Missing;
        for (int i = 0; i < source.Length; ++i)
        {
            if (source[i] is null) throw new ArgumentException("A source row is null.", nameof(source));
            if (entries.TryGetValue(selectKey(source[i]), out var entry))
                entry.Index = entry.Index == Missing ? i : Duplicate;
        }
        indexed = source;
    }

    private void EnsureIdle()
    {
        if (evaluating)
            throw new InvalidOperationException("Cannot modify or re-enter a batch during validation.");
    }
}
