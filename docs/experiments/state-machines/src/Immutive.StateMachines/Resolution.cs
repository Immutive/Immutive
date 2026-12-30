namespace Immutive.StateMachines;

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
public readonly record struct ResolutionEvidence(Resolution Outcome, string Reference)
{
    internal bool IsValid => Outcome is Resolution.Applied or Resolution.NotAppliedAndFenced &&
        !string.IsNullOrWhiteSpace(Reference);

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
    public Execution<TState> Resolve(RequestKey key, long expectedVersion, ResolutionEvidence evidence)
    {
        if (!evidence.IsValid) throw new ArgumentException("Supply a conclusion and evidence reference.", nameof(evidence));
        return Reconcile(key, expectedVersion, evidence);
    }

    private bool Matches(in JournalEntry<TState, TInput, TEffect> entry) =>
        entry.Definition == operation.Definition && entry.Receiver == Analysis.Receiver &&
        entry.Assumptions == operation.Assumptions && entry.Guarantee == operation.Guarantee &&
        operation.Machine.Valid(entry.Before) && operation.Machine.Valid(entry.After);

    private static Execution<TState> Receipt(in JournalEntry<TState, TInput, TEffect> entry) =>
        new(entry.Status, entry.Status == ExecutionStatus.Completed ? entry.After : entry.Before);

    private Execution<TState> Reconcile(RequestKey key, long version, ResolutionEvidence? evidence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key.RequestId);
        if (!journal.Enter()) return Busy();
        try
        {
            if (key.ResourceId != journal.ResourceId || !journal.Find(key.RequestId, out var entry) ||
                entry.Version != version || Analysis.Receiver != receiver.Contract || !Matches(entry))
                return new(ExecutionStatus.Conflict, default!, "Review target does not match the saved plan.");
            if (evidence is { } proof)
            {
                if (entry.Evidence == proof) return Receipt(entry);
                if (entry.Status != ExecutionStatus.NeedsReview)
                    return new(ExecutionStatus.Conflict, default!, "Only a pending review can be resolved.");
                var final = entry with { Evidence = proof, Status = proof.Status };
                journal.Save(final);
                return Receipt(final);
            }
            if (entry.Status == ExecutionStatus.Uncertain)
                journal.Save(entry with { Status = ExecutionStatus.NeedsReview });
            else if (entry.Status != ExecutionStatus.NeedsReview)
                return new(ExecutionStatus.Conflict, default!, "Request already closed.");
            return new(ExecutionStatus.NeedsReview, entry.Before, "Reconcile externally before resuming work.");
        }
        finally { journal.Exit(); }
    }
}
