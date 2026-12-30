namespace Immutive.StateMachines;

/// <summary>Run one transition with one external effect, retaining its plan for safe recovery.</summary>
/// <remarks>
/// Keep at most one unresolved request per resource across processes, including during review.
/// Persist its unique ID. Check the resource version before applying any historical receipt.
/// Exceptions propagate. Reload by ID after an interruption. Never infer failure from a lost reply.
/// This type has no background worker, retries at most once per call and never rolls back a device.
/// </remarks>
public sealed class DurableMachine<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    private readonly StateMachine<TState, TInput, TEffect> machine;
    private readonly string definition;
    private readonly ITransitionStore<TState, TInput, TEffect> store;
    private readonly IEffectHandler<TEffect> handler;

    /// <summary>Bind a rule version to a trusted store and the endpoint it describes.</summary>
    public DurableMachine(StateMachine<TState, TInput, TEffect> machine, string definition,
        ITransitionStore<TState, TInput, TEffect> store, IEffectHandler<TEffect> handler)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(handler);
        this.machine = machine;
        this.definition = definition;
        this.store = store;
        this.handler = handler;
    }

    /// <summary>Submit a new request or resume a matching one without evaluating the decision again.</summary>
    /// <remarks>Supply the authoritative state for new requests. For duplicates, use the original state
    /// and input. Equality uses the default comparers. A rejection does not reserve the ID.</remarks>
    public Execution<TState> Submit(string requestId, TState state, TInput input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(input);
        if (store.Load(requestId) is { } saved)
        {
            if (!EqualityComparer<TState>.Default.Equals(state, saved.Before) ||
                !EqualityComparer<TInput>.Default.Equals(input, saved.Input))
                return Conflict("This ID belongs to different input or state.");
            return Restore(requestId, saved);
        }

        var result = machine.Step(state, input);
        if (!result.Accepted) return new(ExecutionStatus.Rejected, state, result.Error);

        var safety = handler.ReplaySafety;
        if (!Known(safety)) return Conflict("Unsupported replay policy.");
        var entry = new Checkpoint<TState, TInput, TEffect>(
            definition, requestId, state, input, result.State, result.Effect, safety, CheckpointStage.Prepared);
        if (!store.TryCreate(entry)) return Conflict("The request ID was already claimed.");
        return Dispatch(entry);
    }

    /// <summary>Read the latest journal entry and take at most one safe attempt. Never creates new work.</summary>
    /// <remarks>A completed result belongs to that request. Later requests may have superseded it.</remarks>
    public Execution<TState> Resume(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        return store.Load(requestId) is { } saved
            ? Restore(requestId, saved)
            : new(ExecutionStatus.NotFound, default!, "No checkpoint for this ID.");
    }

    private Execution<TState> Restore(string id, in Checkpoint<TState, TInput, TEffect> entry)
    {
        if (entry.RequestId != id || entry.Definition != definition ||
            !Known(entry.ReplaySafety) || entry.ReplaySafety != handler.ReplaySafety)
            return Conflict("The request, definition or replay policy changed.");
        if (entry.Input is null || entry.Effect is null || !machine.Valid(entry.Before) || !machine.Valid(entry.After))
            return Conflict("Invalid checkpoint values.");

        switch (entry.Stage)
        {
            case CheckpointStage.Completed:
                return new(ExecutionStatus.Completed, entry.After);
            case CheckpointStage.NeedsReview:
                return new(ExecutionStatus.NeedsReview, entry.Before);
            case CheckpointStage.Dispatching when entry.ReplaySafety == ReplaySafety.None:
                return store.TryAdvance(id, CheckpointStage.Dispatching, CheckpointStage.NeedsReview)
                    ? new(ExecutionStatus.NeedsReview, entry.Before)
                    : Conflict("The checkpoint changed before review.");
            case CheckpointStage.Prepared:
            case CheckpointStage.Dispatching:
                return Dispatch(entry);
            default:
                return Conflict("Unknown checkpoint stage.");
        }
    }

    private Execution<TState> Dispatch(in Checkpoint<TState, TInput, TEffect> entry)
    {
        string id = entry.RequestId;
        if (entry.Stage == CheckpointStage.Prepared &&
            !store.TryAdvance(id, CheckpointStage.Prepared, CheckpointStage.Dispatching))
            return Conflict("The checkpoint changed before dispatch.");

        // Only positive confirmation permits committing the new state.
        if (handler.Apply(id, entry.Effect) != EffectOutcome.Confirmed)
            return new(ExecutionStatus.Uncertain, entry.Before);

        return store.TryAdvance(id, CheckpointStage.Dispatching, CheckpointStage.Completed)
            ? new(ExecutionStatus.Completed, entry.After)
            : Conflict("Effect confirmed but the journal changed. Reload this ID.");
    }

    private static bool Known(ReplaySafety safety) =>
        safety is ReplaySafety.None or ReplaySafety.Deduplicated or ReplaySafety.Idempotent;

    private static Execution<TState> Conflict(string reason) => new(ExecutionStatus.Conflict, default!, reason);
}
