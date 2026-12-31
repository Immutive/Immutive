using System.Runtime.CompilerServices;

namespace Immutive.StateMachines;

/// <summary>Implement on a readonly struct for local transitions in a tight loop.</summary>
/// <remarks>Keep both methods pure and use immutable values. No initial state is stored.</remarks>
public interface ITransitionRule<TState, TInput> where TState : notnull where TInput : notnull
{
    /// <summary>Check both the source and the proposed target.</summary>
    bool IsValid(TState state);

    /// <summary>Propose a transition for a valid source without side effects.</summary>
    Decision<TState> Decide(TState state, TInput input);
}

/// <summary>Run a local rule without constructing delegates.</summary>
public static class TransitionRuleExtensions
{
    /// <summary>Check the supplied state on every call, including the first one. A rejection keeps it intact.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static StepResult<TState> Step<TState, TInput, TRule>(this TRule rule, TState state, TInput input)
        where TState : notnull where TInput : notnull where TRule : struct, ITransitionRule<TState, TInput>
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(input);
        if (!rule.IsValid(state)) return new(state, Invariant<TState>.InvalidSource);
        var decision = rule.Decide(state, input);
        if (!decision.Accepted) return StepResult<TState>.Declined(state, decision.Error);
        return rule.IsValid(decision.Next) ? new(decision.Next, null) : new(state, Invariant<TState>.InvalidTarget);
    }
}

/// <summary>A reusable transition rule. Use Step for a supplied state or Start for synchronized state management.</summary>
/// <remarks>Use deterministic, side-effect-free delegates and deeply immutable inputs and states.</remarks>
public sealed class Transition<TState, TEvent> where TState : notnull where TEvent : notnull
{
    private readonly Rule rule;

    private readonly struct Rule(Func<TState, TEvent, Decision<TState>> decide, Invariant<TState> invariant)
        : ITransitionRule<TState, TEvent>
    {
        public bool IsValid(TState state) => invariant.Allows(state);
        public Decision<TState> Decide(TState state, TEvent input) => decide(state, input);
    }

    /// <summary>Check the initial state and retain the rule and optional invariant.</summary>
    public Transition(TState initial, Func<TState, TEvent, Decision<TState>> decide,
        Func<TState, bool>? isValid = null)
    {
        ArgumentNullException.ThrowIfNull(decide);
        rule = new(decide, new(initial, isValid));
        Initial = initial;
    }

    /// <summary>The validated starting value.</summary>
    public TState Initial { get; }

    /// <summary>Create an independent state machine at the initial state and version zero.</summary>
    public StateMachine<TState, TEvent> Start() => new(this);

    /// <summary>Evaluate once for a valid source. A rejection preserves the source.</summary>
    /// <exception cref="InvalidOperationException">The rule returned an uninitialized decision.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StepResult<TState> Step(TState state, TEvent input) => rule.Step(state, input);
}

/// <summary>A pure transition that proposes a new state and zero or more ordered commands.</summary>
/// <remarks>State, event and commands must be deeply immutable. Step never performs I/O.</remarks>
public sealed class Transition<TState, TEvent, TCommand>
    where TState : notnull where TEvent : notnull where TCommand : notnull
{
    private readonly Func<TState, TEvent, Decision<TState, TCommand>> decide;
    private readonly Invariant<TState> invariant;

    /// <summary>Check the initial state and retain the rule and optional invariant.</summary>
    public Transition(TState initial, Func<TState, TEvent, Decision<TState, TCommand>> decide,
        Func<TState, bool>? isValid = null)
    {
        ArgumentNullException.ThrowIfNull(decide);
        invariant = new(initial, isValid);
        Initial = initial;
        this.decide = decide;
    }

    /// <summary>The validated starting value.</summary>
    public TState Initial { get; }

    /// <summary>Create an independent state machine at the initial state and version zero.</summary>
    public StateMachine<TState, TEvent, TCommand> Start() => new(this);

    /// <summary>Evaluate without changing any state or executing commands. A rejection has no commands.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StepResult<TState, TCommand> Step(TState state, TEvent input)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(input);
        if (!invariant.Allows(state)) return new(new(state, Invariant<TState>.InvalidSource), default);
        var proposal = decide(state, input);
        var change = proposal.Change;
        if (!change.Accepted) return new(StepResult<TState>.Declined(state, change.Error), default);
        return invariant.Allows(change.Next)
            ? new(new(change.Next, null), proposal.Commands)
            : new(new(state, Invariant<TState>.InvalidTarget), default);
    }

    internal bool Valid(TState state) => state is not null && invariant.Allows(state);
}

internal readonly struct Invariant<TState> where TState : notnull
{
    internal const string InvalidSource = "Invalid source state.";
    internal const string InvalidTarget = "Invalid target state.";
    private readonly Func<TState, bool>? predicate;

    internal Invariant(TState initial, Func<TState, bool>? predicate)
    {
        ArgumentNullException.ThrowIfNull(initial);
        this.predicate = predicate;
        if (!Allows(initial)) throw new ArgumentException("Invalid initial state.", nameof(initial));
    }

    internal bool Allows(TState state) => predicate == null || predicate(state);
}
