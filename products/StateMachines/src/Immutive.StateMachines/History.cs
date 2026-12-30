using System.Collections.Immutable;

namespace Immutive.StateMachines;

/// <summary>A bounded, immutable edit history. Keep the returned history only when the edit succeeds.</summary>
/// <remarks>
/// Use immutable snapshots. Old histories remain usable and retain their own values.
/// Serialize publication in the application. Moving the cursor cannot undo external effects.
/// </remarks>
public sealed class History<T> where T : notnull
{
    private readonly ImmutableList<T> entries;
    private readonly int index;
    private readonly int capacity;

    /// <summary>Start at revision zero. Capacity counts changes, excluding the initial value.</summary>
    /// <param name="initial">The first snapshot.</param>
    /// <param name="capacity">Maximum undo depth. Zero keeps only the current value.</param>
    public History(T initial, int capacity)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        this.capacity = capacity;
        entries = [initial];
        Current = initial;
    }

    private History(ImmutableList<T> entries, int index, int capacity, long revision)
    {
        this.entries = entries;
        this.index = index;
        this.capacity = capacity;
        Current = entries[index];
        Revision = revision;
    }

    /// <summary>The snapshot at this position.</summary>
    public T Current { get; }

    /// <summary>Number of records and moves along this branch. Sibling branches can have the same revision.</summary>
    public long Revision { get; }

    /// <summary>Whether the previous snapshot is available.</summary>
    public bool CanUndo => index > 0;

    /// <summary>Whether the next snapshot is available.</summary>
    public bool CanRedo => index + 1 < entries.Count;

    /// <summary>Return a new history with one more edit, even for equal values. Discard redo on that branch.</summary>
    public History<T> Record(T next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var kept = CanRedo ? entries.RemoveRange(index + 1, entries.Count - index - 1) : entries;
        if (index == capacity) kept = kept.RemoveAt(0);
        return new(kept.Add(next), kept.Count, capacity, checked(Revision + 1));
    }

    /// <summary>Return a history one step back (-1) or forward (+1), or null for any unavailable or invalid move.</summary>
    public History<T>? Move(int delta) => delta == -1 && CanUndo || delta == 1 && CanRedo
        ? new(entries, index + delta, capacity, checked(Revision + 1))
        : null;
}
