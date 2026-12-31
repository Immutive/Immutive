using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

namespace Trial;

// Optional adapter to the existing breadth-first checker. Core has no dependency on it.
public static class Exploration
{
    public static Observations<S,E,C> Explore<S,E,C>(this Machine<S,E,C> machine, IReadOnlyList<E> inputs,
        int maxStates, IEqualityComparer<S>? equality = null, int maxTransitions = 100_000)
        where S:notnull where E:notnull where C:notnull =>
        new(machine, inputs, maxStates, equality ?? EqualityComparer<S>.Default, maxTransitions);
}

public sealed class Observations<S,E,C> where S:notnull where E:notnull where C:notnull
{
    // The comparer is per exploration, never global. It must preserve all observations.
    private readonly struct Key(S value, IEqualityComparer<S> equality) : IEquatable<Key>
    {
        private readonly IEqualityComparer<S> comparer = equality;
        internal S Value { get; } = value;
        public bool Equals(Key other) => ReferenceEquals(comparer, other.comparer) && comparer.Equals(Value, other.Value);
        public override bool Equals(object? obj) => obj is Key other && Equals(other);
        public override int GetHashCode() => comparer.GetHashCode(Value);
    }

    private readonly StateSpace<Key,E,StepResult<Key,Step<S,C>>> graph;

    internal Observations(Machine<S,E,C> machine, IReadOnlyList<E> inputs, int maxStates,
        IEqualityComparer<S> equality, int maxTransitions)
    {
        // Record all observations, including rejected inputs, with their actual successor.
        var observer = new StateMachine<Key,E,Step<S,C>>(new(machine.Initial, equality), (key, e) =>
        {
            var step = machine.Step(key.Value, e);
            return Decision<Key,Step<S,C>>.Accept(new(step.State, equality), step);
        });
        graph = observer.Explore(inputs, maxStates, maxTransitions);
    }

    public int StateCount => graph.StateCount;
    public int TransitionCount => graph.TransitionCount;
    public bool IsComplete => graph.IsComplete;
    public CheckResult<E> EveryStep(Func<S,E,Step<S,C>,bool> predicate) =>
        graph.EveryStep((before, input, result) => predicate(before.Value, input, result.Effect));
    public CheckResult<E> Always(Func<S,bool> predicate) => graph.Always(key => predicate(key.Value));
    public CheckResult<E> CanReach(Func<S,bool> predicate) => graph.CanReach(key => predicate(key.Value));
    public CheckResult<E> CanReachFromEveryState(Func<S,bool> predicate) =>
        graph.CanReachFromEveryState(key => predicate(key.Value));
}
