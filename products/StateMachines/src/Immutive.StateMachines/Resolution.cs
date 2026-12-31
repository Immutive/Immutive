namespace Immutive.StateMachines.Recovery;

/// <summary>Conclusions established outside the host after an ambiguous operation.</summary>
public enum Resolution
{
    /// <summary>The proposed effect is durably confirmed and no harmful duplicate can follow.</summary>
    Applied = 1,
    /// <summary>The effect never happened and the receiver has ruled out any future arrival taking effect.</summary>
    NotAppliedAndFenced
}

/// <summary>The caller supplies an independently verified conclusion and the reference to its evidence.
/// An empty result or a timeout is insufficient. Do not store credentials or sensitive evidence here.</summary>
public sealed record ResolutionEvidence(RequestKey Key, long Version, Resolution Outcome, string Reference)
{
    internal bool IsValid => Outcome is Resolution.Applied or Resolution.NotAppliedAndFenced &&
        !string.IsNullOrWhiteSpace(Key.ResourceId) && !string.IsNullOrWhiteSpace(Key.RequestId) &&
        Version >= 0 && !string.IsNullOrWhiteSpace(Reference);

    internal ExecutionStatus Status => Outcome == Resolution.Applied
        ? ExecutionStatus.Completed : ExecutionStatus.NotApplied;
}

public sealed partial class BoundOperation<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    /// <summary>Freeze an unresolved request for external review without attempting another send.</summary>
    public Execution<TState> RequestReview(RequestKey key, long expectedVersion) =>
        Reconcile(key, expectedVersion, null);

    /// <summary>Finalize a previously reviewed request. The caller must authenticate the evidence and
    /// establish its meaning. Both outcomes consume the version and permanently close this ID.</summary>
    public Execution<TState> Resolve(ResolutionEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (!evidence.IsValid) throw new ArgumentException("Supply a target, conclusion and evidence reference.", nameof(evidence));
        return Reconcile(evidence.Key, evidence.Version, evidence);
    }

    private bool Matches(in JournalEntry<TState, TInput, TEffect> entry) =>
        entry.Definition == operation.Definition && entry.Receiver == contract &&
        entry.Assumptions == operation.Assumptions && entry.Guarantee == operation.Guarantee &&
        operation.Transition.Valid(entry.Before) && operation.Transition.Valid(entry.After);

    private bool Matches(in OperationJournal<TState, TInput, TEffect>.Closed entry) =>
        entry.Policy.Definition == operation.Definition && entry.Policy.Receiver == contract &&
        entry.Policy.Assumptions == operation.Assumptions && entry.Policy.Guarantee == operation.Guarantee &&
        operation.Transition.Valid(entry.Before) && operation.Transition.Valid(entry.After);

    private Execution<TState> Reconcile(RequestKey key, long version, ResolutionEvidence? evidence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key.RequestId);
        if (!journal.Enter()) return Busy();
        try
        {
            if (key.ResourceId != journal.ResourceId || contract != receiver.Contract)
                return new(ExecutionStatus.Conflict, default!, "Resource or receiver changed.");
            if (journal.Source.PendingRequestId != key.RequestId)
            {
                if (evidence != null && journal.FindClosed(key.RequestId, out var closed) &&
                    closed.Version == version && closed.Evidence == evidence && Matches(closed))
                    return closed.Receipt;
                return new(ExecutionStatus.Conflict, default!, "No matching review.");
            }
            var entry = journal.Outstanding;
            if (entry.Version != version || !Matches(entry))
                return new(ExecutionStatus.Conflict, default!, "Review target does not match the saved plan.");
            if (evidence is { } proof)
            {
                if (entry.Status != ExecutionStatus.NeedsReview)
                    return new(ExecutionStatus.Conflict, default!, "Only a pending review can be resolved.");
                var final = entry with { Evidence = proof, Status = proof.Status };
                journal.Save(final);
                return new(final.Status, final.Status == ExecutionStatus.Completed ? final.After : final.Before);
            }
            if (entry.Status == ExecutionStatus.Uncertain)
                journal.Save(entry with { Status = ExecutionStatus.NeedsReview });
            return new(ExecutionStatus.NeedsReview, entry.Before, "Reconcile externally before resuming work.");
        }
        finally { journal.Exit(); }
    }
}
