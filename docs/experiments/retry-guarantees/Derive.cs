// The mask of a path is the union of promises that could have stopped a
// particular step. The path survives a contract iff their intersection is empty.
internal sealed record Step(string Event, string Observed, string Value, int Runs, bool Recorded,
    bool Pending, Command Next, Promise BlockedBy)
{
    public static Step From<T>(Edge<T> e) where T : struct =>
        new(e.Event, e.Observed, e.To.Value.ToString()!, e.To.Runs, e.To.Recorded, e.To.Pending, e.To.Next, e.BlockedBy);
}

internal sealed record Failure(string Reason, bool Progress, int Blockers, Step[] Path);

internal sealed class Analysis(Policy policy, Failure[] failures, int examined)
{
    public Policy Policy => policy;
    public int Examined => examined;
    public int[] SafetyCuts { get; } = Cuts.Minimal(failures.Where(f => !f.Progress).Select(f => f.Blockers));
    public int[] ProgressCuts { get; } = Cuts.Minimal(failures.Where(f => f.Progress).Select(f => f.Blockers));
    public int[] Solutions { get; } = Cuts.Hit(failures.Select(f => f.Blockers));

    public bool Safe(int promises) => SafetyCuts.All(bits => (bits & promises) != 0);
    public bool Progress(int promises) => ProgressCuts.All(bits => (bits & promises) != 0);

    public Failure? Counterexample(int promises, bool? progress = null) =>
        failures.Where(f => (!progress.HasValue || f.Progress == progress) && (f.Blockers & promises) == 0)
                .MinBy(f => f.Path.Length);
}

internal sealed class Inconclusive(string message) : Exception(message);
internal readonly record struct Plan(Promise Requires, Policy Controller);

internal static class Derive
{
    public static Plan[] Plans<T>(Goal<T> goal, Func<Policy, bool>? allowed = null) where T : struct
    {
        var policies = Policy.Candidates().Where(p => allowed?.Invoke(p) ?? true);
        return Plans(policies.Select(p => Explore(goal, p)).ToArray());
    }

    public static Plan[] Plans(Analysis[] choices) =>
        MinimalContracts(choices).Select(mask => new Plan((Promise)mask,
            choices.First(r => r.Solutions.Contains(mask)).Policy)).ToArray();

    private sealed record Node<T>(State<T> State, int Blockers, Node<T>? Previous = null,
        Edge<T> Incoming = default) where T : struct
    {
        public Node<T> Take(Edge<T> edge) => new(edge.To, Blockers | (int)edge.BlockedBy, this, edge);

        public Step[] Path()
        {
            var steps = new Stack<Step>();
            for (var p = this; p.Previous is not null; p = p.Previous)
                steps.Push(Step.From(p.Incoming));
            return steps.ToArray();
        }
    }

    public static Analysis Explore<T>(Goal<T> goal, Policy policy, int budget = 4096) where T : struct
    {
        var model = new Protocol<T>(goal, policy);
        var queue = new Queue<Node<T>>();
        var reached = new Dictionary<State<T>, List<int>>();
        var failures = new Dictionary<(bool, int), Failure>();
        int examined = 0;

        void Record(Node<T> node, string reason, bool progress)
        {
            var key = (progress, node.Blockers);
            if (!failures.TryGetValue(key, out var earlier))
                failures[key] = new(reason, progress, node.Blockers, node.Path());
            else
            {
                var path = node.Path();
                if (path.Length < earlier.Path.Length) failures[key] = new(reason, progress, node.Blockers, path);
            }
        }

        queue.Enqueue(new(model.Start, 0));
        while (queue.TryDequeue(out var node))
        {
            var state = node.State;
            if (!reached.TryGetValue(state, out var masks)) reached[state] = masks = [];
            // Same state, weaker or equal requirements on missing promises.
            // Its suffixes already cover every continuation of this prefix.
            if (masks.Any(m => (m & node.Blockers) == m)) continue;
            masks.RemoveAll(m => (m & node.Blockers) == node.Blockers);
            masks.Add(node.Blockers);
            if (++examined > budget) throw new Inconclusive($"{goal.Name}/{policy.Name} state budget exhausted");

            if (model.Violation(state) is string reason)
            {
                Record(node, reason, progress: false);
                continue;
            }

            bool total = state.Rank == 0;
            foreach (var edge in model.Steps(state))
            {
                var next = node.Take(edge);
                if (edge.Reliable)
                {
                    total |= edge.BlockedBy == Promise.None;
                    if (state.Equals(edge.To))
                        Record(next, "permanent wait after recovery", progress: true);
                    else if (edge.To.Rank >= state.Rank)
                        throw new Inconclusive("Recovery rank does not cover this edge");
                }
                queue.Enqueue(next);
            }
            if (!total) throw new Inconclusive("No unconditional recovery transition");
        }
        return new(policy, failures.Values.ToArray(), examined);
    }

    // Existential choice of one fixed controller per contract. The controller
    // never sees receipt, queue, execution count or the current fault.
    public static int[] MinimalContracts(IEnumerable<Analysis> choices) =>
        Cuts.Minimal(choices.SelectMany(result => result.Solutions));
}
