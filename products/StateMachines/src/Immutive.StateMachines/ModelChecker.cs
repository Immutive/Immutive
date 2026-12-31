using System.Collections.Immutable;

namespace Immutive.StateMachines.Verification;

/// <summary>A conclusion about the declared inputs, initial state and transition function.</summary>
public enum Verdict
{
    /// <summary>Exploration stopped before this question could be decided.</summary>
    Inconclusive,
    /// <summary>The property holds in the specified model.</summary>
    Satisfied,
    /// <summary>The property fails in the specified model.</summary>
    Violated
}

/// <summary>The shortest input trace to a counterexample or a positive reachability witness.
/// Empty for the initial state and when no trace applies. Always inspect Verdict.</summary>
public sealed record CheckResult<TInput>(Verdict Verdict, ImmutableArray<TInput> Trace) where TInput : notnull;

/// <summary>Explore the real Step function without executing external operations.</summary>
/// <remarks>Supply all relevant inputs in a stable order. Use pure, terminating functions and immutable values.
/// Equal states under default equality must agree on all observations and future behavior.</remarks>
public static class ModelChecker
{
    /// <summary>Start at Initial. Stop before storing a state or transition beyond either positive limit.</summary>
    public static StateSpace<TState, TInput, StepResult<TState>> Explore<TState, TInput>(
        this Transition<TState, TInput> transition, IReadOnlyList<TInput> inputs, int maxStates,
        int maxTransitions = 100_000) where TState : notnull where TInput : notnull
    {
        ArgumentNullException.ThrowIfNull(transition);
        return new(transition.Initial, (state, input) =>
        {
            var step = transition.Step(state, input);
            return (step.State, step);
        }, inputs, maxStates, maxTransitions);
    }

    /// <summary>Explore transitions and their commands without running them. Supply any replies as inputs.
    /// Stop before storing a state or transition beyond either positive limit.</summary>
    public static StateSpace<TState, TInput, StepResult<TState, TCommand>> Explore<TState, TInput, TCommand>(
        this Transition<TState, TInput, TCommand> transition, IReadOnlyList<TInput> inputs, int maxStates,
        int maxTransitions = 100_000) where TState : notnull where TInput : notnull where TCommand : notnull
    {
        ArgumentNullException.ThrowIfNull(transition);
        return new(transition.Initial, (state, input) =>
        {
            var step = transition.Step(state, input);
            return (step.State, step);
        }, inputs, maxStates, maxTransitions);
    }

    /// <summary>Track a finite observation alongside the state. Update it after every step,
    /// including refused inputs. The limit counts distinct pairs.</summary>
    public static StateSpace<(TState State, TMemory Memory), TInput, StepResult<TState>>
        Explore<TState, TInput, TMemory>(this Transition<TState, TInput> transition,
            IReadOnlyList<TInput> inputs, TMemory initialMemory,
            Func<TMemory, TInput, StepResult<TState>, TMemory> remember,
            int maxStates, int maxTransitions = 100_000)
        where TState : notnull where TInput : notnull where TMemory : notnull
    {
        ArgumentNullException.ThrowIfNull(transition);
        return Observe(transition.Initial, transition.Step, result => result.State, inputs,
            initialMemory, remember, maxStates, maxTransitions);
    }

    /// <summary>Track a finite observation of all steps, including refusals and command lists.
    /// The limit counts distinct pairs. No command runs. Supply any replies as inputs.</summary>
    public static StateSpace<(TState State, TMemory Memory), TInput, StepResult<TState, TCommand>>
        Explore<TState, TInput, TCommand, TMemory>(this Transition<TState, TInput, TCommand> transition,
            IReadOnlyList<TInput> inputs, TMemory initialMemory,
            Func<TMemory, TInput, StepResult<TState, TCommand>, TMemory> remember,
            int maxStates, int maxTransitions = 100_000)
        where TState : notnull where TInput : notnull where TCommand : notnull where TMemory : notnull
    {
        ArgumentNullException.ThrowIfNull(transition);
        return Observe(transition.Initial, transition.Step, result => result.State, inputs,
            initialMemory, remember, maxStates, maxTransitions);
    }

    /// <summary>Check each retained command in order against the source state and input.
    /// With memory, the source is the (State, Memory) pair before this input.</summary>
    /// <remarks>Reuses the graph without rerunning transitions. A violation gives a shortest input trace.
    /// Otherwise incomplete exploration is inconclusive. A complete graph with no commands satisfies
    /// any command property. Use EveryStep to check that a required command was issued.</remarks>
    public static CheckResult<TInput> EveryCommand<TNode, TInput, TState, TCommand>(
        this StateSpace<TNode, TInput, StepResult<TState, TCommand>> graph,
        Func<TNode, TInput, TCommand, bool> property)
        where TNode : notnull where TInput : notnull where TState : notnull where TCommand : notnull
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(property);
        return graph.EveryStep((before, input, step) =>
        {
            foreach (var command in step.Commands)
                if (!property(before, input, command)) return false;
            return true;
        });
    }

    private static StateSpace<(TState State, TMemory Memory), TInput, TResult> Observe<TState, TInput, TResult, TMemory>(
        TState initial, Func<TState, TInput, TResult> step, Func<TResult, TState> next, IReadOnlyList<TInput> inputs,
        TMemory initialMemory, Func<TMemory, TInput, TResult, TMemory> remember, int maxStates, int maxTransitions)
        where TState : notnull where TInput : notnull where TMemory : notnull
    {
        ArgumentNullException.ThrowIfNull(initialMemory);
        ArgumentNullException.ThrowIfNull(remember);
        return new((initial, initialMemory), (before, input) =>
        {
            var result = step(before.State, input);
            var memory = remember(before.Memory, input, result);
            ArgumentNullException.ThrowIfNull(memory);
            return ((next(result), memory), result);
        }, inputs, maxStates, maxTransitions);
    }
}

/// <summary>A reusable graph in breadth-first order, including refusals and self-loops.</summary>
public sealed class StateSpace<TState, TInput, TResult> where TState : notnull where TInput : notnull
{
    private readonly record struct Node(TState State, int IncomingEdge);
    private readonly record struct Edge(int From, int To, TInput Input, TResult Result);
    private readonly List<Node> nodes = [];
    private readonly List<Edge> edges = [];

    internal StateSpace(TState initial, Func<TState, TInput, (TState, TResult)> step,
        IReadOnlyList<TInput> inputs, int maxStates, int maxTransitions)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxStates);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTransitions);
        int count = inputs.Count;
        if (count == 0) throw new ArgumentException("Supply at least one input.", nameof(inputs));
        for (int i = 0; i < count; i++) ArgumentNullException.ThrowIfNull(inputs[i], nameof(inputs));

        var ids = new Dictionary<TState, int> { [initial] = 0 };
        nodes.Add(new(initial, -1));
        // New nodes join the tail. The first incoming edge is on a shortest path.
        for (int from = 0; from < nodes.Count; from++)
        {
            for (int i = 0; i < count; i++)
            {
                if (edges.Count == maxTransitions) return;
                var input = inputs[i];
                var (state, result) = step(nodes[from].State, input);
                if (!ids.TryGetValue(state, out int to))
                {
                    if (nodes.Count == maxStates) return;
                    to = nodes.Count;
                    ids.Add(state, to);
                    nodes.Add(new(state, edges.Count));
                }
                edges.Add(new(from, to, input, result));
            }
        }
        IsComplete = true;
    }

    /// <summary>True if every reached state has been expanded for every supplied input.</summary>
    public bool IsComplete { get; }

    /// <summary>Number of distinct retained states, including Initial.</summary>
    public int StateCount => nodes.Count;

    /// <summary>Number of retained steps, including rejections and repeated targets.</summary>
    public int TransitionCount => edges.Count;

    /// <summary>Does the property hold in every reachable state, including Initial?</summary>
    public CheckResult<TInput> Always(Func<TState, bool> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        for (int i = 0; i < nodes.Count; i++)
            if (!property(nodes[i].State)) return new(Verdict.Violated, Path(i));
        return new(IsComplete ? Verdict.Satisfied : Verdict.Inconclusive, []);
    }

    /// <summary>Check the source, input and actual result of every step, including rejected inputs.</summary>
    public CheckResult<TInput> EveryStep(Func<TState, TInput, TResult, bool> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        foreach (var edge in edges)
            if (!property(nodes[edge.From].State, edge.Input, edge.Result))
                return new(Verdict.Violated, Path(edge.From).Add(edge.Input));
        return new(IsComplete ? Verdict.Satisfied : Verdict.Inconclusive, []);
    }

    /// <summary>Can some sequence of zero or more inputs reach the target from Initial?</summary>
    public CheckResult<TInput> CanReach(Func<TState, bool> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        for (int i = 0; i < nodes.Count; i++)
            if (target(nodes[i].State)) return new(Verdict.Satisfied, Path(i));
        return new(IsComplete ? Verdict.Violated : Verdict.Inconclusive, []);
    }

    /// <summary>Is there a path to the target from each reachable state (AG EF)?
    /// Returns a shortest path to a state with no such option. Requires complete exploration.
    /// This does not imply eventual progress under arbitrary input choices.</summary>
    public CheckResult<TInput> CanReachFromEveryState(Func<TState, bool> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!IsComplete) return new(Verdict.Inconclusive, []);

        // Reverse reachability from all targets, including zero-length paths.
        var reached = new bool[nodes.Count];
        var queue = new Queue<int>();
        var predecessors = new List<int>?[nodes.Count];
        foreach (var edge in edges)
            (predecessors[edge.To] ??= []).Add(edge.From);
        for (int i = 0; i < nodes.Count; i++)
            if (target(nodes[i].State)) Visit(i);
        while (queue.TryDequeue(out int to))
            if (predecessors[to] is { } sources)
                foreach (int from in sources) Visit(from);

        for (int i = 0; i < nodes.Count; i++)
            if (!reached[i]) return new(Verdict.Violated, Path(i));
        return new(Verdict.Satisfied, []);

        void Visit(int id)
        {
            if (reached[id]) return;
            reached[id] = true;
            queue.Enqueue(id);
        }
    }

    private ImmutableArray<TInput> Path(int id)
    {
        var path = ImmutableArray.CreateBuilder<TInput>();
        while (id != 0)
        {
            var edge = edges[nodes[id].IncomingEdge];
            path.Add(edge.Input);
            id = edge.From;
        }
        path.Reverse();
        return path.ToImmutable();
    }
}
