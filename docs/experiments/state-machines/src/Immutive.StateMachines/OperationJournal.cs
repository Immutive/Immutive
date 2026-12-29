namespace Immutive.StateMachines;

/// <summary>The last published state. A pending request can have an unknown external outcome.</summary>
public readonly record struct ResourceSnapshot<TState>(long Version, TState State, string? PendingRequestId)
    where TState : notnull;

/// <summary>An immutable plan and its progress. Version is the source version.
/// The first record is Uncertain. An optional second record changes only Status.</summary>
public readonly record struct JournalEntry<TState, TInput, TEffect>(
    RequestKey Key, string Definition, long Version, TState Before, TInput Input, TState After, TEffect Effect,
    Assumptions Assumptions, Guarantee Guarantee, ReceiverContract Receiver, DateTimeOffset Started, ExecutionStatus Status)
    where TState : notnull where TInput : notnull where TEffect : notnull;

/// <summary>One exclusive owner for a resource. Shares admission, version and history across runners.</summary>
/// <remarks>
/// Without an append callback this journal lives only in memory. With one, supply a trusted, ordered log,
/// exclusive ownership across all instances and processes, a stable initial state and lossless equality for stored values.
/// All accepted IDs are retained. If persistence throws, reopen from the authoritative log.
/// </remarks>
public sealed class OperationJournal<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    private readonly Dictionary<string, JournalEntry<TState, TInput, TEffect>> history = new(StringComparer.Ordinal);
    private readonly Action<JournalEntry<TState, TInput, TEffect>>? append;
    private readonly Lock gate = new();
    private ResourceSnapshot<TState> current;
    private int active;
    private volatile bool faulted;

    /// <summary>Rebuild an index from the complete trusted log. Append must durably write exactly one
    /// record atomically before returning. Never reopen from a prefix or a stale log.</summary>
    public OperationJournal(string resourceId, TState initial,
        Action<JournalEntry<TState, TInput, TEffect>>? append = null,
        IEnumerable<JournalEntry<TState, TInput, TEffect>>? history = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentNullException.ThrowIfNull(initial);
        if (history != null && append == null)
            throw new ArgumentException("Reopening a log requires its writer.", nameof(append));
        ResourceId = resourceId;
        this.append = append;
        current = new(0, initial, null);
        if (history is null) return;
        foreach (var entry in history)
        {
            Validate(entry);
            Publish(entry);
        }
    }

    /// <summary>Stable resource identity also used for receiver deduplication.</summary>
    public string ResourceId { get; }

    /// <summary>Read the latest local snapshot, independent of any receipt's age.</summary>
    public ResourceSnapshot<TState> Current
    {
        get
        {
            lock (gate)
            {
                ThrowIfFaulted();
                return current;
            }
        }
    }

    internal bool Enter()
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) return false;
        if (!faulted) return true;
        Exit();
        throw new InvalidOperationException("Ambiguous journal write. Reopen from the complete log.");
    }

    private void ThrowIfFaulted()
    {
        if (faulted) throw new InvalidOperationException("Ambiguous journal write. Reopen from the complete log.");
    }

    internal void Exit() => Volatile.Write(ref active, 0);

    // Only the exclusive writer reads or mutates the history index.
    internal bool Find(string id, out JournalEntry<TState, TInput, TEffect> entry) =>
        history.TryGetValue(id, out entry);

    internal void Save(in JournalEntry<TState, TInput, TEffect> entry)
    {
        try
        {
            append?.Invoke(entry);
            lock (gate) Publish(entry);
        }
        catch
        {
            faulted = true;
            throw;
        }
    }

    private void Publish(in JournalEntry<TState, TInput, TEffect> entry)
    {
        history[entry.Key.RequestId] = entry;
        current = entry.Status == ExecutionStatus.Completed
            ? new(entry.Version + 1, entry.After, null)
            : new(entry.Version, entry.Before, entry.Key.RequestId);
    }

    private void Validate(in JournalEntry<TState, TInput, TEffect> entry)
    {
        if (entry.Key.ResourceId != ResourceId || string.IsNullOrWhiteSpace(entry.Key.RequestId) ||
            string.IsNullOrWhiteSpace(entry.Definition) || entry.Version != current.Version ||
            entry.Version == long.MaxValue || entry.Input is null || entry.Effect is null ||
            entry.Before is null || entry.After is null ||
            !EqualityComparer<TState>.Default.Equals(current.State, entry.Before))
            throw new InvalidDataException("Invalid resource, identity, version or source.");
        entry.Assumptions.Validate(entry.Guarantee);
        entry.Receiver.Validate();
        if (entry.Status == ExecutionStatus.Uncertain && current.PendingRequestId == null &&
            !history.ContainsKey(entry.Key.RequestId)) return;
        if (entry.Status is ExecutionStatus.Completed or ExecutionStatus.NeedsReview &&
            current.PendingRequestId == entry.Key.RequestId && history.TryGetValue(entry.Key.RequestId, out var saved)
            && saved.Status == ExecutionStatus.Uncertain && saved with { Status = entry.Status } == entry) return;
        throw new InvalidDataException("Unexpected journal sequence or changed plan.");
    }
}
