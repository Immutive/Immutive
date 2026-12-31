using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Immutive.StateMachines;

/// <summary>Propose a change or reject an event with types inferred from the values.</summary>
public static class Decision
{
    /// <summary>Propose the next state without issuing commands.</summary>
    public static Decision<TState> Accept<TState>(TState next) where TState : notnull => new(next);

    /// <summary>Propose the next state and commands in issuance order.</summary>
    public static Decision<TState, TCommand> Accept<TState, TCommand>(
        TState next, params ImmutableArray<TCommand> commands)
        where TState : notnull where TCommand : notnull => new(next, commands);

    /// <summary>A refusal with a domain reason. Only valid when created by <see cref="Reject"/>.</summary>
    public readonly struct Rejection
    {
        internal Rejection(string error) => Error = error;
        internal string? Error { get; }
    }

    /// <summary>Keep the input state, issue no commands and report a nonempty domain reason.</summary>
    public static Rejection Reject(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new(error);
    }
}

/// <summary>A proposed next state or a rejection. A default decision is invalid.</summary>
public readonly struct Decision<TState> where TState : notnull
{
    internal readonly bool Accepted;
    internal readonly TState Next;
    internal readonly string? Error;

    /// <summary>Propose the next state. The transition still checks its invariant.</summary>
    internal Decision(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        Next = next;
        Accepted = true;
    }

    private Decision(Decision.Rejection rejection)
    {
        Next = default!;
        Error = rejection.Error ?? throw new InvalidOperationException("Uninitialized rejection.");
    }

    /// <summary>Use the reason returned by <see cref="Decision.Reject"/> for this state.</summary>
    public static implicit operator Decision<TState>(Decision.Rejection rejection) => new(rejection);
}

/// <summary>Propose a state with an ordered command sequence, or reject the event.</summary>
public readonly struct Decision<TState, TCommand> where TState : notnull where TCommand : notnull
{
    internal readonly Decision<TState> Change;
    internal readonly ImmutableArray<TCommand> Commands;

    /// <summary>Propose the next state with zero or more deeply immutable commands.</summary>
    internal Decision(TState next, ImmutableArray<TCommand> commands)
    {
        Change = new(next);
        if (commands.IsDefault) throw new ArgumentException("Uninitialized commands.", nameof(commands));
        if (default(TCommand) is null)
            foreach (var command in commands) ArgumentNullException.ThrowIfNull(command);
        Commands = commands;
    }

    private Decision(Decision<TState> change) => (Change, Commands) = (change, []);

    /// <summary>Use a state-only decision in a transition that can also issue commands.</summary>
    public static implicit operator Decision<TState, TCommand>(Decision<TState> change) => new(change);

    /// <summary>Reject without issuing commands.</summary>
    public static implicit operator Decision<TState, TCommand>(Decision.Rejection rejection) =>
        new((Decision<TState>)rejection);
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
            "The rule must propose a state or reject explicitly."));

    /// <summary>True only for an explicit acceptance satisfying the invariant.</summary>
    public bool Accepted { get; }

    /// <summary>The new value on acceptance, the original on rejection.</summary>
    public TState State => Accepted || Error != null ? state
        : throw new InvalidOperationException("Uninitialized step result.");

    /// <summary>The reason for rejection, or null for an accepted transition.</summary>
    public string? Error { get; }
}

/// <summary>A checked transition. No commands have been executed.</summary>
public readonly struct StepResult<TState, TCommand> where TState : notnull where TCommand : notnull
{
    private readonly StepResult<TState> result;
    private readonly ImmutableArray<TCommand> commands;

    internal StepResult(StepResult<TState> result, ImmutableArray<TCommand> commands)
        => (this.result, this.commands) = (result, commands);

    /// <summary>True if both the proposal and its state were accepted.</summary>
    public bool Accepted => result.Accepted;

    /// <summary>The proposed value on acceptance, the original on rejection.</summary>
    public TState State => result.State;

    /// <summary>The reason for rejection, or null for an accepted transition.</summary>
    public string? Error => result.Error;

    /// <summary>Commands in proposal order. Empty on rejection or a command-free acceptance.</summary>
    public ImmutableArray<TCommand> Commands => Accepted ? commands : [];
}
