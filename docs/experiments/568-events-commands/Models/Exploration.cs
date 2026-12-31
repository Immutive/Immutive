using System.Collections.Immutable;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

namespace Trial;

// Optional adapter to the existing breadth-first checker. Core has no dependency on it.
public static class Exploration
{
    public static Observations<S,E,C> Explore<S,E,C>(this Machine<S,E,C> machine, IReadOnlyList<E> inputs,
        int maxStates = 10_000, IEqualityComparer<S>? equality = null, int maxTransitions = 100_000)
        where S:notnull where E:notnull where C:notnull =>
        new(machine, inputs, maxStates, equality ?? EqualityComparer<S>.Default, maxTransitions);

    // Named constants only. In particular this is not every representation of a flags enum.
    public static Observations<S,E,C> Explore<S,E,C>(this Machine<S,E,C> machine,
        int maxStates = 10_000, int maxTransitions = 100_000)
        where S:notnull where E:struct, Enum where C:notnull =>
        machine.Explore(Enum.GetValues<E>().Distinct().ToArray(), maxStates, maxTransitions: maxTransitions);
}

// Counts refer to explored edges, not executions. Absence is only reported on a closed graph.
public sealed record ExplorationDiagnostics<S,E>(bool IsComplete, int AcceptedTransitions, int Commands,
    int ConstraintRejections, ImmutableArray<E> FirstConstraintTrace, ImmutableArray<E> NeverAccepted,
    ImmutableArray<S> NoAcceptedEvent, ImmutableArray<S> NoChangeOrCommand);

// Use reference identity. Two different edges must remain distinguishable even when E.Equals
// or S.Equals ignores a part of the input. Each retained edge has exactly one occurrence.
public sealed class Occurrence<S,E>
{
    internal Occurrence(S before, E input) => (Before, Event) = (before, input);
    public S Before { get; }
    public E Event { get; }
}

public sealed class TrackedCommands<S,E,C> where E : notnull
{
    private readonly Func<Func<Occurrence<S,E>?,C,bool>, CheckResult<E>> verify;
    internal TrackedCommands(Func<Func<Occurrence<S,E>?,C,bool>, CheckResult<E>> verify) =>
        this.verify = verify;

    // The occurrence is the last matching transition strictly BEFORE the current input.
    public CheckResult<E> EveryCommand(Func<Occurrence<S,E>?,C,bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return verify(predicate);
    }
}

public sealed class Observations<S,E,C> where S:notnull where E:notnull where C:notnull
{
    // Equality must preserve all future observations, including those used by the predicates.
    private readonly struct Key(S value, IEqualityComparer<S> equality) : IEquatable<Key>
    {
        private readonly IEqualityComparer<S> comparer = equality;
        internal S Value { get; } = value;
        public bool Equals(Key other) => ReferenceEquals(comparer, other.comparer) && comparer.Equals(Value, other.Value);
        public override bool Equals(object? obj) => obj is Key other && Equals(other);
        public override int GetHashCode() => comparer.GetHashCode(Value);
    }

    private readonly Key initial;
    private readonly E[] events;
    private readonly int[] slots;
    private readonly int stateLimit, transitionLimit;
    private readonly StateSpace<Key,int,StepResult<Key,Step<S,C>>> graph;
    private readonly Lazy<ExplorationDiagnostics<S,E>> diagnostics;

    internal Observations(Machine<S,E,C> machine, IReadOnlyList<E> inputs, int maxStates,
        IEqualityComparer<S> equality, int maxTransitions)
    {
        // Snapshot the alphabet, preserving different input positions even when E.Equals coalesces them.
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(inputs);
        events = inputs.ToArray();
        foreach (var input in events) ArgumentNullException.ThrowIfNull(input);
        slots = Enumerable.Range(0, events.Length).ToArray();
        initial = new(machine.Initial, equality);
        (stateLimit, transitionLimit) = (maxStates, maxTransitions);
        var observer = new StateMachine<Key,int,Step<S,C>>(initial, (key, index) =>
        {
            var step = machine.Step(key.Value, events[index]);
            return Decision<Key,Step<S,C>>.Accept(new(step.State, equality), step);
        });
        graph = observer.Explore(slots, maxStates, maxTransitions);
        diagnostics = new(Describe);
    }

    public int StateCount => graph.StateCount;
    public int TransitionCount => graph.TransitionCount;
    public bool IsComplete => graph.IsComplete;
    public ExplorationDiagnostics<S,E> Diagnostics => diagnostics.Value;

    private CheckResult<E> Translate(CheckResult<int> result) =>
        new(result.Verdict, result.Trace.Select(i => events[i]).ToImmutableArray());

    public CheckResult<E> EveryStep(Func<S,E,Step<S,C>,bool> predicate) =>
        Translate(graph.EveryStep((before, i, result) => predicate(before.Value, events[i], result.Effect)));
    public CheckResult<E> Always(Func<S,bool> predicate) => Translate(graph.Always(key => predicate(key.Value)));
    public CheckResult<E> CanReach(Func<S,bool> predicate) => Translate(graph.CanReach(key => predicate(key.Value)));
    public CheckResult<E> CanReachFromEveryState(Func<S,bool> predicate) =>
        Translate(graph.CanReachFromEveryState(key => predicate(key.Value)));

    public CheckResult<E> EveryCommand(Func<S,E,C,bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return EveryStep((s, e, step) => step.Commands.All(c => predicate(s, e, c)));
    }

    private readonly record struct Memory(Occurrence<S,E>? Last);
    private sealed record Edge(Key Next, Step<S,C> Step, Occurrence<S,E>? Match);

    // Build a finite product with a single observed occurrence, using the original checker.
    // Reuse the edges, including refusals. Never invoke the rule again or track just a BFS parent.
    public TrackedCommands<S,E,C> TrackLast(Func<E,Step<S,C>,bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (!IsComplete) return new(_ => new(Verdict.Inconclusive, []));
        var table = new Dictionary<(Key,int), Edge>(TransitionCount);
        graph.EveryStep((before, i, result) =>
        {
            var step = result.Effect;
            var occurrence = match(events[i], step) ? new Occurrence<S,E>(before.Value, events[i]) : null;
            table.Add((before, i), new(result.State, step, occurrence));
            return true;
        });
        var recorded = new StateMachine<Key,int,Edge>(initial, (state, i) =>
        {
            var edge = table[(state, i)];
            return Decision<Key,Edge>.Accept(edge.Next, edge);
        });
        var product = recorded.Explore(slots, new Memory(null),
            (history, _, result) => result.Effect.Match is { } hit ? new Memory(hit) : history,
            stateLimit, transitionLimit);
        return new(predicate => Translate(product.EveryStep((before, _, result) =>
            result.Effect.Step.Commands.All(c => predicate(before.Memory.Last, c)))));
    }

    private ExplorationDiagnostics<S,E> Describe()
    {
        int accepted = 0, commands = 0, filtered = 0;
        var used = new bool[events.Length];
        var enabled = new HashSet<Key>();
        var changes = new HashSet<Key>();
        graph.EveryStep((before, i, result) =>
        {
            var step = result.Effect;
            if (step.ConstraintRejected) ++filtered;
            if (step.Accepted)
            {
                ++accepted;
                enabled.Add(before);
                used[i] = true;
                commands += step.Commands.Length;
                if (!step.Commands.IsEmpty || !before.Equals(result.State)) changes.Add(before);
            }
            return true;
        });

        var none = ImmutableArray.CreateBuilder<S>();
        var idle = ImmutableArray.CreateBuilder<S>();
        if (IsComplete) graph.Always(key =>
        {
            if (!enabled.Contains(key)) none.Add(key.Value);
            else if (!changes.Contains(key)) idle.Add(key.Value);
            return true;
        });
        return new(IsComplete, accepted, commands, filtered,
            filtered == 0 ? [] : EveryStep((_, _, step) => !step.ConstraintRejected).Trace,
            IsComplete ? events.Where((_, i) => !used[i]).ToImmutableArray() : [],
            none.ToImmutable(), idle.ToImmutable());
    }
}
