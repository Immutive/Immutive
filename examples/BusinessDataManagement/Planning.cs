using Immutive.StateMachines;

namespace BusinessDataManagement;

internal enum StepKind { Automatic, Question, Review, Commit }

// A question models the affirmative branch only. An actual answer, a write,
// or any other I/O belongs to the caller. These functions must be pure.
internal sealed record Operation<T>(string Id, int Cost, StepKind Kind,
    Func<T, bool> Requires, Func<T, T> Effect) where T : notnull;

internal enum SearchStatus { Found, Unreachable, Limit }
internal sealed record Route<T>(SearchStatus Status, IReadOnlyList<Operation<T>> Steps,
    long Cost, int Expanded) where T : notnull;

internal static class Planner
{
    private readonly struct Rule<T>(Func<T, bool> valid) : ITransitionRule<T, Operation<T>> where T : notnull
    {
        public bool IsValid(T state) => valid(state);

        public Decision<T> Decide(T state, Operation<T> op) => op.Requires(state)
            ? Decision<T>.Accept(op.Effect(state))
            : Decision<T>.Reject("Precondition failed.");
    }

    // Recheck the proposed state change when consuming a selected step.
    // The host must separately obtain any consent and confirm any actual write.
    internal static T Apply<T>(T state, Operation<T> operation, Func<T, bool> valid) where T : notnull
    {
        CheckDefinition(operation);
        var result = new Rule<T>(valid).Step(state, operation);
        return result.Accepted ? result.State : throw new InvalidOperationException(result.Error);
    }

    private static void CheckDefinition<T>(Operation<T> operation) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation.Id);
        ArgumentOutOfRangeException.ThrowIfNegative(operation.Cost);
        if (!Enum.IsDefined(operation.Kind)) throw new ArgumentException("Unknown operation kind.");
        ArgumentNullException.ThrowIfNull(operation.Requires);
        ArgumentNullException.ThrowIfNull(operation.Effect);
    }

    // A* over immutable values, or Dijkstra without an estimate. The caller
    // must supply a pure lower bound on remaining cost (zero at every goal).
    // Equality must include all facts affecting the above or the transitions.
    internal static Route<T> Find<T>(T start, Func<T, bool> goal, IEnumerable<Operation<T>> operations,
        Func<T, bool> valid, int limit = 4096, Func<T, long>? estimate = null) where T : notnull
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(valid);
        if (!valid(start)) throw new ArgumentException("Invalid initial state.", nameof(start));

        var actions = operations.ToArray();
        foreach (var op in actions) CheckDefinition(op);
        Array.Sort(actions, (a, b) => StringComparer.Ordinal.Compare(a.Id, b.Id));
        for (int i = 1; i < actions.Length; i++)
            if (actions[i - 1].Id == actions[i].Id)
                throw new ArgumentException($"Duplicate operation ID: {actions[i].Id}", nameof(operations));

        return Explore(start, goal, _ => actions, valid, limit, estimate);
    }

    // The synthesis path discovers applicable operations only when visiting
    // a state. Its generator yields unique IDs in deterministic order.
    internal static Route<T> Explore<T>(T start, Func<T, bool> goal, Func<T, IEnumerable<Operation<T>>> expand,
        Func<T, bool> valid, int limit, Func<T, long>? estimate = null) where T : notnull
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        if (!valid(start)) throw new ArgumentException("Invalid initial state.", nameof(start));
        var rule = new Rule<T>(valid);
        var costs = new Dictionary<T, long> { [start] = 0 };
        var via = new Dictionary<T, (T Parent, Operation<T> Action)>();
        // A sum of two nonnegative longs fits in a ulong. Prefer smaller
        // remaining cost on ties, then insertion order after ordinal sorting.
        var pending = new PriorityQueue<(T State, long Cost), (ulong Total, long Remaining, long Sequence)>();
        long sequence = 0;
        void Enqueue(T state, long cost)
        {
            long remaining = estimate?.Invoke(state) ?? 0;
            ArgumentOutOfRangeException.ThrowIfNegative(remaining, nameof(estimate));
            if (remaining != 0 && goal(state))
                throw new ArgumentException("Estimated cost at a goal must be zero.", nameof(estimate));
            pending.Enqueue((state, cost), ((ulong)cost + (ulong)remaining, remaining, sequence++));
        }

        Enqueue(start, 0);
        int expanded = 0;
        while (pending.TryDequeue(out var entry, out _))
        {
            var (state, currentCost) = entry;
            if (costs[state] != currentCost) continue;
            if (goal(state))
            {
                var steps = new List<Operation<T>>();
                while (via.TryGetValue(state, out var edge))
                {
                    steps.Add(edge.Action);
                    state = edge.Parent;
                }
                steps.Reverse();
                return new(SearchStatus.Found, steps.AsReadOnly(), currentCost, expanded);
            }
            // Count only non-goal states we actually expand. A cutoff does
            // not establish that the goal is unreachable.
            if (expanded == limit) return new(SearchStatus.Limit, [], 0, expanded);
            expanded++;
            foreach (var op in expand(state))
            {
                CheckDefinition(op);
                var result = rule.Step(state, op);
                if (!result.Accepted) continue;
                T next = result.State;
                if (op.Kind == StepKind.Commit && !goal(next)) continue;
                long cost = checked(currentCost + op.Cost);
                if (costs.TryGetValue(next, out long previous) && previous <= cost) continue;
                costs[next] = cost;
                via[next] = (state, op);
                Enqueue(next, cost);
            }
        }
        return new(SearchStatus.Unreachable, [], 0, expanded);
    }
}
