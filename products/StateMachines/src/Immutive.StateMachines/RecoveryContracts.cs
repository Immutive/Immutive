namespace Immutive.StateMachines.Recovery;

/// <summary>What an endpoint actually guarantees when the same operation is sent again.</summary>
public enum ReplaySafety
{
    /// <summary>No safe retry after an uncertain result. This is the default.</summary>
    None,
    /// <summary>The endpoint durably deduplicates this key together with its effect.</summary>
    Deduplicated,
    /// <summary>All consequences of a repeat are safe, even if it arrives after newer operations.</summary>
    Idempotent
}

/// <summary>How much the host knows after an attempt.</summary>
public enum EffectOutcome
{
    /// <summary>The effect may or may not have happened.</summary>
    Unknown,
    /// <summary>The requested result is durably established.</summary>
    Confirmed
}

/// <summary>Host-visible outcome. Only Completed establishes the new local state.</summary>
public enum ExecutionStatus
{
    /// <summary>The effect and resulting state are confirmed.</summary>
    Completed = 1,
    /// <summary>The rule or invariant rejected this input before a write.</summary>
    Rejected,
    /// <summary>Dispatch has no confirmed outcome. Resume by the same request ID.</summary>
    Uncertain,
    /// <summary>Automatic execution stopped. Reconcile the external outcome before proceeding.</summary>
    NeedsReview,
    /// <summary>Another write won, or the stored identity, state or policy does not match.</summary>
    Conflict,
    /// <summary>No request with this ID was found.</summary>
    NotFound,
    /// <summary>A different request is unresolved or this resource is already executing.</summary>
    Busy,
    /// <summary>External evidence established no effect and ruled out any future application for this ID.</summary>
    NotApplied
}

/// <summary>An outcome for a specific request. It does not track the latest resource state.</summary>
public readonly struct Execution<TState> where TState : notnull
{
    private readonly TState state;

    internal Execution(ExecutionStatus status, TState state, string? error = null)
        => (Status, this.state, Error) = (status, state, error);

    /// <summary>The outcome. Only Completed is a success.</summary>
    public ExecutionStatus Status { get; }

    /// <summary>True when State can be read.</summary>
    public bool HasState => Status is ExecutionStatus.Completed or ExecutionStatus.Rejected
        or ExecutionStatus.Uncertain or ExecutionStatus.NeedsReview or ExecutionStatus.NotApplied;

    /// <summary>The request's target on completion, otherwise its source when present.
    /// Even an invalid source is returned on rejection. This value does not establish what a device did.</summary>
    /// <exception cref="InvalidOperationException">This outcome has no reliable state.</exception>
    public TState State => HasState ? state : throw new InvalidOperationException("No confirmed local state.");

    /// <summary>An explanation for rejection, conflict or a missing request.</summary>
    public string? Error { get; }
}
