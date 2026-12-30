namespace BusinessDataManagement;

internal static class PlanningChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException($"Planning: {reason}");
    }

    private static Operation<int> Edge(string id, int from, int to, int cost, StepKind kind = StepKind.Automatic)
        => new(id, cost, kind, x => x == from, _ => to);

    private static void Reject<TException>(Action operation) where TException : Exception
    {
        try { operation(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}");
    }

    internal static void Run()
    {
        static bool Valid(int state) => state is >= 0 and <= 3;
        static bool Goal(int state) => state == 3;
        Operation<int>[] steps =
        [
            Edge("commit", 2, 3, 0, StepKind.Commit),
            Edge("c", 1, 2, 1),
            Edge("b", 0, 1, 1),
            Edge("a", 0, 1, 1, StepKind.Question),
            Edge("early", 0, 2, 0, StepKind.Commit),
            Edge("expensive", 0, 3, 8, StepKind.Commit),
            Edge("invalid", 0, 4, 0),
            Edge("shortcut", 4, 3, 0),
            Edge("cycle", 1, 1, 0),
            new("disabled", 0, StepKind.Automatic, _ => false, _ => throw new InvalidOperationException())
        ];
        var plan = Planner.Find(0, Goal, steps, Valid, 3);
        Check(plan.Status == SearchStatus.Found && plan.Cost == 2 && plan.Expanded == 3 &&
              plan.Steps.Select(op => op.Id).SequenceEqual(["a", "c", "commit"]), "invalid shortest path");
        Reject<InvalidOperationException>(() => Planner.Apply(0, steps[0], Valid));
        Reject<InvalidOperationException>(() => Planner.Apply(0, steps[6], Valid));
        Reject<InvalidOperationException>(() => Planner.Apply(4, steps[7], Valid));
        Reject<ArgumentException>(() => Planner.Find(0, Goal, steps.Append(steps[0]), Valid));
        Reject<ArgumentException>(() => Planner.Find(4, Goal, steps, Valid));
        Reject<ArgumentOutOfRangeException>(() => Planner.Find(0, Goal, [Edge("bad", 0, 1, -1)], Valid));
        var stopped = Planner.Find(0, Goal, steps, Valid, 2);
        Check(stopped.Status == SearchStatus.Limit && stopped.Steps.Count == 0 && stopped.Expanded == 2,
            "a more expensive goal exists but is not certified yet");
        Check(Planner.Find(3, Goal, steps, Valid, 0).Status == SearchStatus.Found, "already at goal");
        Check(Planner.Find(0, Goal, [Edge("loop", 0, 0, 0)], Valid, 1).Status == SearchStatus.Unreachable,
            "exhaustion at the budget boundary");
        Check(Planner.Find(0, Goal, [Edge("x", 0, 1, int.MaxValue), Edge("y", 1, 3, int.MaxValue)], Valid)
            .Cost == 2L * int.MaxValue, "cost overflow");
        CheckEstimates();
        AllThreeNodeGraphs();
    }

    private static void CheckEstimates()
    {
        static bool Goal(int state) => state == 3;
        static bool Valid(int _) => true;
        Operation<int>[] fork =
        [
            Edge("a", 0, 1, 1), Edge("b", 0, 2, 2),
            Edge("c", 1, 3, 2), Edge("d", 2, 3, 1)
        ];
        var plain = Planner.Find(0, Goal, fork, Valid);
        var zero = Planner.Find(0, Goal, fork, Valid, estimate: _ => 0);
        Check(plain.Steps.SequenceEqual(zero.Steps) && plain.Expanded == zero.Expanded,
            "zero estimate changed Dijkstra ordering");
        Check(Planner.Find(0, Goal, fork, Valid, 2).Status == SearchStatus.Limit, "unguided cutoff");
        var guided = Planner.Find(0, Goal, fork, Valid, 2, x => 3 - x);
        Check(guided.Status == SearchStatus.Found && guided.Cost == plain.Cost && guided.Expanded == 2 &&
            guided.Steps.Select(op => op.Id).SequenceEqual(["b", "d"]), "prefer smaller estimate on ties");
        Check(Planner.Find(0, Goal, fork, Valid, 1, x => 3 - x).Status == SearchStatus.Limit, "guided cutoff");

        // Admissible but inconsistent: state 1 is expanded, then reached more cheaply via 2.
        var reopened = Planner.Find(0, Goal,
            [Edge("a", 0, 1, 3), Edge("b", 0, 2, 1), Edge("c", 2, 1, 1), Edge("d", 1, 3, 2)],
            Valid, estimate: x => x == 2 ? 3 : 0);
        Check(reopened.Status == SearchStatus.Found && reopened.Cost == 4 &&
            reopened.Steps.Select(op => op.Id).SequenceEqual(["b", "c", "d"]), "failed to reopen state");
        Reject<ArgumentOutOfRangeException>(() => Planner.Find(0, Goal, fork, Valid, estimate: _ => -1));
        Reject<ArgumentException>(() => Planner.Find(0, Goal, fork, Valid, estimate: _ => 1));
        Reject<ArgumentException>(() => Planner.Find(3, Goal, fork, Valid, estimate: _ => 1));
    }

    // Each of six directed edges is absent, free or costs one. On three nodes
    // with nonnegative costs an optimal path is empty, direct or uses one relay.
    private static void AllThreeNodeGraphs()
    {
        const int absent = 100;
        int pairs = 0;
        for (int code = 0; code < 729; code++)
        {
            var weights = new int[3, 3];
            var ops = new List<Operation<int>>();
            int digits = code;
            for (int from = 0; from < 3; from++)
            for (int to = 0; to < 3; to++)
            {
                if (from == to) continue;
                int digit = digits % 3;
                digits /= 3;
                weights[from, to] = digit == 0 ? absent : digit - 1;
                if (digit != 0) ops.Add(Edge($"{from}-{to}", from, to, digit - 1));
            }

            for (int source = 0; source < 3; source++)
            for (int target = 0; target < 3; target++)
            {
                int Distance(int from)
                {
                    if (from == target) return 0;
                    int relay = 3 - from - target;
                    return Math.Min(weights[from, target], weights[from, relay] + weights[relay, target]);
                }
                int best = Distance(source);
                var forward = Planner.Find(source, x => x == target, ops, _ => true);
                var reverse = Planner.Find(source, x => x == target, ops.AsEnumerable().Reverse(), _ => true);
                Check(forward.Status == reverse.Status && forward.Steps.SequenceEqual(reverse.Steps),
                    "sensitive to declaration order");
                var guided = Planner.Find(source, x => x == target, ops, _ => true, estimate: x => Distance(x));
                Check(guided.Status == forward.Status && guided.Cost == forward.Cost &&
                    guided.Steps.Sum(op => op.Cost) == guided.Cost &&
                    (guided.Status != SearchStatus.Found ||
                     guided.Steps.Aggregate(source, (x, op) => Planner.Apply(x, op, _ => true)) == target),
                    "A* and Dijkstra disagree");
                if (best == absent)
                    Check(forward.Status == SearchStatus.Unreachable && forward.Steps.Count == 0, "spurious route");
                else
                {
                    int end = forward.Steps.Aggregate(source, (x, op) => Planner.Apply(x, op, _ => true));
                    Check(forward.Status == SearchStatus.Found && forward.Cost == best &&
                        forward.Steps.Sum(op => op.Cost) == best && end == target, "incorrect plan or cost");
                }
                pairs++;
            }
        }
        Console.WriteLine($"PASS planner: Dijkstra and A* on {pairs} pairs on 729 graphs, reversed declarations, replay, costs, guards and limits");
    }
}
