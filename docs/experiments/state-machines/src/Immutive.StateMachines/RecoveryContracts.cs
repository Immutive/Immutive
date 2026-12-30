namespace Immutive.StateMachines;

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

/// <summary>A synchronous endpoint. Its replay guarantee must remain true for the life of the request.</summary>
public interface IEffectHandler<in TEffect> where TEffect : notnull
{
    /// <summary>The endpoint's guarantee. Use None unless retry is justified.</summary>
    ReplaySafety ReplaySafety { get; }

    /// <summary>Attempt an immutable effect. A missing or ambiguous reply is Unknown.</summary>
    EffectOutcome Apply(string requestId, TEffect effect);
}

/// <summary>Durable progress of a single request. Zero is invalid.</summary>
public enum CheckpointStage
{
    /// <summary>The plan exists and dispatch has not been authorized yet.</summary>
    Prepared = 1,
    /// <summary>Dispatch was authorized. Its outcome may be unknown.</summary>
    Dispatching,
    /// <summary>The effect and local transition have been confirmed.</summary>
    Completed,
    /// <summary>The outcome needs external reconciliation. Automatic retries are disabled.</summary>
    NeedsReview
}

/// <summary>A trusted, persisted plan. Only Stage may change after insertion.</summary>
/// <remarks>
/// Use a new Definition for incompatible changes to rules, serialization or endpoint identity.
/// Store immutable values losslessly. The runner reads the latest entry itself on recovery.
/// </remarks>
public readonly record struct Checkpoint<TState, TInput, TEffect>(
    string Definition, string RequestId, TState Before, TInput Input, TState After, TEffect Effect,
    ReplaySafety ReplaySafety, CheckpointStage Stage)
    where TState : notnull where TInput : notnull where TEffect : notnull;

/// <summary>Atomic persistence for a single immutable plan per request ID.</summary>
/// <remarks>
/// Use stable ordinal IDs and strongly consistent reads. Writes must be durable before returning true.
/// Never replace or delete live entries. Serialize callers for each resource across all processes.
/// </remarks>
public interface ITransitionStore<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    /// <summary>Return the latest entry, or null only for a genuinely absent ID. Throw on read failure.</summary>
    Checkpoint<TState, TInput, TEffect>? Load(string requestId);

    /// <summary>Insert a prepared plan only if the ID is absent. Return false on conflict.</summary>
    bool TryCreate(in Checkpoint<TState, TInput, TEffect> checkpoint);

    /// <summary>Atomically advance only the stage if it matches expected. Return false on conflict.</summary>
    bool TryAdvance(string requestId, CheckpointStage expected, CheckpointStage next);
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
