using System.Runtime.CompilerServices;

namespace Immutive.StateMachines;

/// <summary>A rule's proposal. Return Accept or Reject explicitly. A default decision is invalid.</summary>
public readonly struct Decision<TState> where TState : notnull
{
    internal readonly bool Accepted;
    internal readonly TState Next;
    internal readonly string? Error;

    private Decision(bool accepted, TState next, string? error)
        => (Accepted, Next, Error) = (accepted, next, error);

    /// <summary>Propose the next state. The machine still checks its invariant.</summary>
    public static Decision<TState> Accept(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return new(true, next, null);
    }

    /// <summary>Keep the input state and report a nonempty domain reason.</summary>
    public static Decision<TState> Reject(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new(false, default!, error);
    }
}

/// <summary>A rule's proposal for a transition with one external effect.</summary>
public readonly struct Decision<TState, TEffect> where TState : notnull where TEffect : notnull
{
    internal readonly Decision<TState> Change;
    internal readonly TEffect Effect;

    private Decision(Decision<TState> change, TEffect effect) => (Change, Effect) = (change, effect);

    /// <summary>Propose a state and an immutable description of the required effect.</summary>
    public static Decision<TState, TEffect> Accept(TState next, TEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return new(Decision<TState>.Accept(next), effect);
    }

    /// <summary>Keep the input state without issuing an effect.</summary>
    public static Decision<TState, TEffect> Reject(string error) => new(Decision<TState>.Reject(error), default!);
}

/// <summary>The result of evaluating a local transition.</summary>
public readonly struct StepResult<TState> where TState : notnull
{
    private readonly TState state;

    internal StepResult(TState state, string? error)
        => (this.state, Error, Accepted) = (state, error, error == null);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static StepResult<TState> Declined(TState source, string? error)
        => new(source, error ?? throw new InvalidOperationException(
            "The rule must return Accept or Reject explicitly."));

    /// <summary>True only for an explicit acceptance satisfying the invariant.</summary>
    public bool Accepted { get; }

    /// <summary>The new value on acceptance, the original on rejection.</summary>
    public TState State => Accepted || Error != null ? state
        : throw new InvalidOperationException("Uninitialized step result.");

    /// <summary>The reason for rejection, or null for an accepted transition.</summary>
    public string? Error { get; }
}

/// <summary>A checked plan. No external operation has run yet.</summary>
public readonly struct StepResult<TState, TEffect> where TState : notnull where TEffect : notnull
{
    private readonly StepResult<TState> result;
    private readonly TEffect effect;

    internal StepResult(StepResult<TState> result, TEffect effect) => (this.result, this.effect) = (result, effect);

    /// <summary>True if both the proposal and its state were accepted.</summary>
    public bool Accepted => result.Accepted;

    /// <summary>The proposed value on acceptance, the original on rejection.</summary>
    public TState State => result.State;

    /// <summary>The reason for rejection, or null for an accepted transition.</summary>
    public string? Error => result.Error;

    /// <summary>The proposed effect. Throws if no plan was accepted.</summary>
    public TEffect Effect => Accepted ? effect : throw new InvalidOperationException("No accepted effect.");
}
