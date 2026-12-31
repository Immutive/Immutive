namespace Immutive.StateMachines.Recovery;

/// <summary>The last published state. A pending request can have an unknown external outcome.</summary>
public readonly record struct ResourceSnapshot<TState>(long Version, TState State, string? PendingRequestId)
    where TState : notnull;

/// <summary>An immutable plan and its progress. Version is the source version.
/// Uncertain may advance to Completed, or to NeedsReview followed by an evidenced resolution.</summary>
public readonly record struct JournalEntry<TState, TInput, TEffect>(
    RequestKey Key, string Definition, long Version, TState Before, TInput Input, TState After, TEffect Effect,
    Assumptions Assumptions, Guarantee Guarantee, ReceiverContract Receiver, DateTimeOffset Started, ExecutionStatus Status)
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    /// <summary>Only present on the final record of an externally reconciled request.</summary>
    public ResolutionEvidence? Evidence { get; init; }
}

/// <summary>One exclusive owner for a resource. Shares admission, version and history across runners.</summary>
/// <remarks>
/// Without an append callback this journal lives only in memory. With one, supply a trusted, ordered log,
/// exclusive ownership across all instances and processes, a stable initial state and lossless equality for stored values.
/// All accepted IDs are retained. If persistence throws, reopen from the authoritative log.
/// </remarks>
public sealed partial class OperationJournal<TState, TInput, TEffect> : IDisposable
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    // Only the outstanding plan can be dispatched. Closed IDs need their identity,
    // original states and receipt, but never the effect or its recovery clock.
    internal sealed record Policy(string Definition, Assumptions Assumptions, Guarantee Guarantee,
        ReceiverContract Receiver);

    internal readonly record struct Closed(long Version, TState Before, TInput Input, TState After,
        Policy Policy, ExecutionStatus Status, ResolutionEvidence? Evidence)
    {
        internal Execution<TState> Receipt =>
            new(Status, Status == ExecutionStatus.Completed ? After : Before);
    }

    private sealed class Index : Dictionary<string, Closed>
    {
        internal JournalEntry<TState, TInput, TEffect> Pending;
        internal Policy? LastPolicy;
    }

    private Index? history;
    private readonly Action<JournalEntry<TState, TInput, TEffect>>? append;
    private readonly Lock gate = new();
    private ResourceSnapshot<TState> current;
    private int active;
    private volatile bool faulted;
    private Action? close;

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
        // A completed request takes two records, or three with review.
        // Streaming files still take one pass, with no eager materialization.
        if (history.TryGetNonEnumeratedCount(out int count) && count >= 2)
        {
            this.history = new();
            this.history.EnsureCapacity(count / 2);
        }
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
                CheckOpen();
                return Source;
            }
        }
    }

    internal bool Enter()
    {
        if (group != null) return group.Enter();
        int previous = Interlocked.CompareExchange(ref active, 1, 0);
        ObjectDisposedException.ThrowIf(previous == -1, this);
        if (previous != 0) return false;
        if (!faulted) return true;
        Exit();
        throw new InvalidOperationException("Ambiguous journal write. Reopen from the complete log.");
    }

    private void CheckOpen()
    {
        group?.Check();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref active) == -1, this);
        if (faulted) throw new InvalidOperationException("Ambiguous journal write. Reopen from the complete log.");
    }

    /// <summary>Release the local file. Wait for any in-flight call before disposing.</summary>
    /// <exception cref="InvalidOperationException">A call is still in progress.</exception>
    public void Dispose()
    {
        int previous = Interlocked.CompareExchange(ref active, -1, 0);
        if (previous == 1) throw new InvalidOperationException("Wait for the active call before disposing.");
        if (previous == 0)
        {
            lock (gate) close?.Invoke();
        }
    }

    /// <summary>Inspect the unresolved plan without authorizing another attempt.</summary>
    public JournalEntry<TState, TInput, TEffect>? Pending
    {
        get
        {
            lock (gate)
            {
                CheckOpen();
                return Source.PendingRequestId is null ? null : Outstanding;
            }
        }
    }

    /// <summary>Look up an external resolution reference. Returns null when there is none.</summary>
    public ResolutionEvidence? FindResolution(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        lock (gate)
        {
            CheckOpen();
            return FindClosed(requestId, out var entry) ? entry.Evidence : null;
        }
    }

    internal void Exit()
    {
        if (group != null) group.Exit();
        else Volatile.Write(ref active, 0);
    }

    // The writer holds Enter across the whole operation. Other readers take gate.
    internal ResourceSnapshot<TState> Source => group == null ? current : indexed!.Current;
    internal JournalEntry<TState, TInput, TEffect> Outstanding =>
        indexed is null ? history!.Pending : indexed.Pending!.Value;

    internal bool FindClosed(string id, out Closed entry)
    {
        if (history != null) return history.TryGetValue(id, out entry);
        if (indexed != null)
        {
            // FindResolution can run while an asynchronous attempt is suspended.
            lock (gate)
            {
                if (indexed.Find(id) is { } row)
                {
                    entry = new(row.Version, row.Before, row.Input, row.After,
                        new(row.Definition, row.Assumptions, row.Guarantee, row.Receiver), row.Status, row.Evidence);
                    return true;
                }
            }
        }
        entry = default;
        return false;
    }

    internal void Save(in JournalEntry<TState, TInput, TEffect> entry)
    {
        try
        {
            append?.Invoke(entry);
            lock (gate)
            {
                if (indexed is null) Publish(entry);
                else
                {
                    indexed.Save(entry);
                    current = indexed.Current;
                }
            }
        }
        catch
        {
            faulted = true;
            throw;
        }
    }

    private void Publish(in JournalEntry<TState, TInput, TEffect> entry)
    {
        var index = history ??= new();
        if (entry.Status is ExecutionStatus.Uncertain or ExecutionStatus.NeedsReview)
        {
            index.Pending = entry;
            current = new(entry.Version, entry.Before, entry.Key.RequestId);
            return;
        }

        var policy = index.LastPolicy;
        if (policy == null || policy.Definition != entry.Definition || policy.Assumptions != entry.Assumptions ||
            policy.Guarantee != entry.Guarantee || policy.Receiver != entry.Receiver)
            index.LastPolicy = policy = new(entry.Definition, entry.Assumptions, entry.Guarantee, entry.Receiver);

        index.Add(entry.Key.RequestId, new(entry.Version, entry.Before, entry.Input, entry.After,
            policy, entry.Status, entry.Evidence));
        index.Pending = default;
        current = new(entry.Version + 1, entry.Status == ExecutionStatus.Completed ? entry.After : entry.Before, null);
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
        if (entry.Status == ExecutionStatus.Uncertain && entry.Evidence == null && current.PendingRequestId == null &&
            history?.ContainsKey(entry.Key.RequestId) != true) return;
        if (current.PendingRequestId == entry.Key.RequestId)
        {
            var saved = Outstanding;
            if (saved with { Status = entry.Status, Evidence = entry.Evidence } != entry)
                throw new InvalidDataException("Changed journal plan.");
            if (saved.Status == ExecutionStatus.Uncertain && entry.Evidence == null &&
                entry.Status is ExecutionStatus.Completed or ExecutionStatus.NeedsReview) return;
            if (saved.Status == ExecutionStatus.NeedsReview && entry.Evidence is { IsValid: true } evidence &&
                entry.Key == evidence.Key && entry.Version == evidence.Version && entry.Status == evidence.Status) return;
        }
        throw new InvalidDataException("Unexpected journal sequence or changed plan.");
    }
}
