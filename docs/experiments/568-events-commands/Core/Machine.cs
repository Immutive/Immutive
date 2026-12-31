using System.Collections.Immutable;

namespace Trial;

// Immutable, non-null values throughout. No serialization, registration or reflection.
public readonly struct Transition<S,C> where S : notnull where C : notnull
{
    private readonly S next;
    internal bool Accepted { get; }
    internal S Next => Accepted ? next : throw new InvalidOperationException();
    internal ImmutableArray<C> Commands { get; }
    internal string? Error { get; }

    public Transition(S next, params ImmutableArray<C> commands)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (commands.IsDefault) throw new ArgumentException("Default command array", nameof(commands));
        if (default(C) is null)
            foreach (var command in commands) ArgumentNullException.ThrowIfNull(command);
        this.next = next;
        Accepted = true;
        Commands = commands;
    }

    private Transition(string error, bool _) => (next, Error, Commands) = (default!, error, []);
    public static Transition<S,C> Reject(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new(reason, false);
    }
}

public readonly record struct Step<S,C>(S State, ImmutableArray<C> Commands, string? Error)
    where S : notnull where C : notnull
{
    private readonly bool initialized = true;
    public bool Accepted => initialized && Error is null;
    // Preserve why a proposed state was filtered. The text is never parsed.
    public bool ConstraintRejected { get; internal init; }
}

// A definition is safe to share if the functions are pure and its data is deeply immutable.
public sealed class Machine<S,E,C> where S : notnull where E : notnull where C : notnull
{
    private readonly Func<S,E,Transition<S,C>> decide;
    private readonly Func<S,bool>? valid;
    public S Initial { get; }

    public Machine(S initial, Func<S,E,Transition<S,C>> rule, Func<S,bool>? isValid = null)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(rule);
        if (isValid != null && !isValid(initial)) throw new ArgumentException("Invalid initial state", nameof(initial));
        (Initial, decide, valid) = (initial, rule, isValid);
    }

    public Step<S,C> Step(S state, E input)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(input);
        if (valid != null && !valid(state)) return new(state, [], "Invalid source state") { ConstraintRejected = true };
        var result = decide(state, input);
        if (!result.Accepted)
            return new(state, [], result.Error ?? throw new InvalidOperationException("Uninitialized transition"));
        if (valid != null && !valid(result.Next)) return new(state, [], "Invalid target state") { ConstraintRejected = true };
        return new(result.Next, result.Commands, null);
    }

    public Instance<S,E,C> CreateInstance() => new(this);
}
