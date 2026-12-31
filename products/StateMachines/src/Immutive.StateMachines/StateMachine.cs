using System.Collections.Immutable;

namespace Immutive.StateMachines;

/// <summary>One consistent observation of a state machine. Versions are local to that machine.</summary>
public readonly record struct Snapshot<TState>(long Version, TState State) where TState : notnull;

/// <summary>The outcome of handling an event, captured before the next event can change the state.</summary>
public readonly struct EventResult<TState> where TState : notnull
{
    private readonly StepResult<TState> step;

    internal EventResult(long version, StepResult<TState> step) => (Version, this.step) = (version, step);

    /// <summary>Number of accepted events so far, including this event if accepted.</summary>
    public long Version { get; }
    /// <summary>The state immediately after this event.</summary>
    public TState State => step.State;
    /// <summary>True when the proposal passed all checks.</summary>
    public bool Accepted => step.Accepted;
    /// <summary>The reason for rejection, or null on acceptance.</summary>
    public string? Error => step.Error;
}

/// <summary>The outcome of one event and its immutable commands. Enumerating again repeats the same values.</summary>
public readonly struct EventResult<TState, TCommand> where TState : notnull where TCommand : notnull
{
    private readonly StepResult<TState, TCommand> step;

    internal EventResult(long version, StepResult<TState, TCommand> step) => (Version, this.step) = (version, step);

    /// <summary>Number of accepted events so far, including this event if accepted.</summary>
    public long Version { get; }
    /// <summary>The state immediately after this event.</summary>
    public TState State => step.State;
    /// <summary>True when accepted, even if no command was issued.</summary>
    public bool Accepted => step.Accepted;
    /// <summary>The reason for rejection, or null on acceptance.</summary>
    public string? Error => step.Error;
    /// <summary>Commands for this event only, in issuance order. Empty on rejection.</summary>
    public ImmutableArray<TCommand> Commands => step.Commands;
    /// <summary>Enumerate this result directly without holding the machine lock.</summary>
    public ImmutableArray<TCommand>.Enumerator GetEnumerator() => Commands.GetEnumerator();
}

/// <summary>Owns one in-memory state and serializes events. Create with Transition.Start().</summary>
public sealed class StateMachine<TState, TEvent> where TState : notnull where TEvent : notnull
{
    private readonly Transition<TState, TEvent> transition;
    private readonly StateOwner<TState> owner;

    internal StateMachine(Transition<TState, TEvent> transition)
        => (this.transition, owner) = (transition, new(transition.Initial));

    /// <summary>Read the state and version together.</summary>
    public Snapshot<TState> Current => owner.Current;

    /// <summary>Evaluate once. Only acceptance advances the version. Recursive handling is invalid.</summary>
    public EventResult<TState> Handle(TEvent input)
    {
        using var scope = owner.Enter();
        var step = transition.Step(owner.State, input);
        return new(owner.Commit(step.Accepted, step.State), step);
    }
}

/// <summary>Serializes events and issues each accepted event's commands to its caller.</summary>
/// <remarks>Created by Transition.Start(). There is no queue, command execution or durable delivery.
/// Concurrent callers may observe results out of version order. Keep transitions pure and short.</remarks>
public sealed class StateMachine<TState, TEvent, TCommand>
    where TState : notnull where TEvent : notnull where TCommand : notnull
{
    private readonly Transition<TState, TEvent, TCommand> transition;
    private readonly StateOwner<TState> owner;

    internal StateMachine(Transition<TState, TEvent, TCommand> transition)
        => (this.transition, owner) = (transition, new(transition.Initial));

    /// <summary>Read the state and version together.</summary>
    public Snapshot<TState> Current => owner.Current;

    /// <summary>Return one event's commands with its committed state, version and decision.</summary>
    /// <remarks>Rejection or an exception leaves state and version unchanged. Accepted events with
    /// zero commands still advance the version. Recursive handling on this machine throws.</remarks>
    public EventResult<TState, TCommand> Handle(TEvent input)
    {
        using var scope = owner.Enter();
        var step = transition.Step(owner.State, input);
        return new(owner.Commit(step.Accepted, step.State), step);
    }
}

// Enter spans exactly one decision and commit. There is no retry of user code after contention.
internal sealed class StateOwner<TState>(TState initial) where TState : notnull
{
    private readonly Lock gate = new();
    private long version;
    internal TState State { get; private set; } = initial;

    internal Snapshot<TState> Current
    {
        get { lock (gate) return new(version, State); }
    }

    internal Lock.Scope Enter()
    {
        if (gate.IsHeldByCurrentThread)
            throw new InvalidOperationException("Cannot handle another event during a transition on this machine.");
        return gate.EnterScope();
    }

    internal long Commit(bool accepted, TState state)
    {
        if (accepted)
        {
            version = checked(version + 1);
            State = state;
        }
        return version;
    }
}
