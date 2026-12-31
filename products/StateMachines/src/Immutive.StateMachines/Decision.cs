using System.Collections.Immutable;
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

/// <summary>Propose a state with an ordered command sequence, or reject the event.</summary>
public readonly struct Decision<TState, TCommand> where TState : notnull where TCommand : notnull
{
    internal readonly Decision<TState> Change;
    internal readonly ImmutableArray<TCommand> Commands;

    /// <summary>Propose the next state with zero or more deeply immutable commands.</summary>
    public Decision(TState next, params ImmutableArray<TCommand> commands)
    {
        Change = Decision<TState>.Accept(next);
        if (commands.IsDefault) throw new ArgumentException("Uninitialized commands.", nameof(commands));
        if (default(TCommand) is null)
            foreach (var command in commands) ArgumentNullException.ThrowIfNull(command);
        Commands = commands;
    }

    private Decision(Decision<TState> rejection) => Change = rejection;

    /// <summary>Propose a state and one command, as required by a durable operation.</summary>
    public static Decision<TState, TCommand> Accept(TState next, TCommand command) => new(next, command);

    /// <summary>Keep the current state without issuing commands.</summary>
    public static Decision<TState, TCommand> Reject(string error) => new(Decision<TState>.Reject(error));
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
