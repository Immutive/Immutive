using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Verification.Verdict;

CheckLimits();
CheckEffects();
CheckMemory();
CheckEquality();
CheckArgumentsAndExceptions();

// Six entries, each accepting state 0, 1 or 2, or rejecting the input.
const int tables = 4 * 4 * 4 * 4 * 4 * 4;
for (int table = 0; table < tables; table++) CheckTable(table);
Console.WriteLine($"Verified {tables} tables, 8 state predicates and 64 step predicates per table.");

static void CheckTable(int table)
{
    int[] states = [0, 1, 2];
    int[] inputs = [0, 1];
    int Choice(int state, int input) => (table >> (2 * (2 * state + input))) & 3;
    var machine = new StateMachine<int, int>(0, (s, i) => Choice(s, i) == 3
        ? Decision<int>.Reject("blocked")
        : Decision<int>.Accept(Choice(s, i)));

    // Floyd-Warshall over the raw table. Rejections and accepted self-loops
    // cannot shorten a path, but both must be observed by EveryStep.
    const int infinity = 100;
    var distance = new int[3, 3];
    foreach (int s in states)
        foreach (int t in states)
            distance[s, t] = s == t ? 0 : Choice(s, 0) == t || Choice(s, 1) == t ? 1 : infinity;
    foreach (int via in states)
        foreach (int s in states)
            foreach (int t in states)
                distance[s, t] = Math.Min(distance[s, t], distance[s, via] + distance[via, t]);

    int[] reachable = states.Where(s => distance[0, s] < infinity).ToArray();
    var graph = machine.Explore(inputs, maxStates: reachable.Length, maxTransitions: 2 * reachable.Length);
    Require(graph.IsComplete && graph.StateCount == reachable.Length && graph.TransitionCount == 2 * reachable.Length);
    Expect(graph.EveryStep((s, i, r) => Choice(s, i) == 3
        ? !r.Accepted && r.State == s && r.Error == "blocked"
        : r.Accepted && r.State == Choice(s, i) && r.Error == null), Satisfied);

    for (int mask = 0; mask < 8; mask++)
    {
        bool Goal(int s) => (mask & (1 << s)) != 0;
        int ToGoal(int s) => states.Where(Goal).Select(t => distance[s, t]).DefaultIfEmpty(infinity).Min();
        bool Stranded(int s) => ToGoal(s) == infinity;
        int trap = reachable.Where(Stranded).Select(s => distance[0, s]).DefaultIfEmpty(infinity).Min();
        CheckPath(graph.CanReach(Goal), Satisfied, ToGoal(0), (_, _, s) => Goal(s), mask);
        CheckPath(graph.Always(s => !Goal(s)), Violated, ToGoal(0), (_, _, s) => Goal(s), mask);
        CheckPath(graph.CanReachFromEveryState(Goal), Violated, trap, (_, _, s) => Stranded(s), mask);
    }

    for (int mask = 0; mask < 64; mask++)
    {
        bool Bad(int s, int i) => (mask & (1 << (2 * s + i))) != 0;
        int shortest = reachable.Where(s => Bad(s, 0) || Bad(s, 1))
            .Select(s => distance[0, s] + 1).DefaultIfEmpty(infinity).Min();
        CheckPath(graph.EveryStep((s, i, _) => !Bad(s, i)), Violated, shortest, (s, i, _) => Bad(s, i), mask);
    }

    void CheckPath(CheckResult<int> result, Verdict onHit, int shortest,
        Func<int, int, int, bool> matches, int mask, [CallerArgumentExpression(nameof(result))] string? test = null)
    {
        bool found = shortest < infinity;
        var expected = found ? onHit : onHit == Satisfied ? Violated : Satisfied;
        int before = -1, input = -1, state = machine.Initial;
        foreach (int item in result.Trace)
        {
            Require(item is 0 or 1);
            (before, input, state) = (state, item, machine.Step(state, item).State);
        }
        if (result.Verdict != expected || result.Trace.Length != (found ? shortest : 0)
            || (found && !matches(before, input, state)))
            throw new InvalidOperationException($"Table {table}, mask {mask}, {test} expected {expected} "
                + $"with length {(found ? shortest : 0)}, got {result.Verdict} [{string.Join(",", result.Trace)}]");
    }
}

static void CheckLimits()
{
    var count = new StateMachine<int, int>(0, (s, i) => Decision<int>.Accept(s + i));
    // The first input wins ties, even when this is the entire retained prefix.
    var tie = count.Explore([2, 1], maxStates: 3, maxTransitions: 2);
    Expect(tie.CanReach(s => s > 0), Satisfied, 2);
    Expect(tie.EveryStep((_, _, _) => false), Violated, 2);
    var byStates = count.Explore([1], maxStates: 2);
    var bySteps = count.Explore([1], maxStates: 3, maxTransitions: 1);
    foreach (var graph in new[] { byStates, bySteps })
    {
        Require(!graph.IsComplete && graph.StateCount == 2 && graph.TransitionCount == 1);
        Expect(graph.CanReach(s => s == 1), Satisfied, 1);
        Expect(graph.CanReach(s => s == 2), Inconclusive);
        Expect(graph.Always(s => s < 1), Violated, 1);
        Expect(graph.Always(s => s < 2), Inconclusive);
        Expect(graph.EveryStep((_, _, r) => r.State < 1), Violated, 1);
        Expect(graph.EveryStep((_, _, r) => r.State < 2), Inconclusive);
        Expect(graph.CanReachFromEveryState(s => s == 0), Inconclusive);
        Expect(graph.CanReachFromEveryState(s => s == 1), Inconclusive);
    }
}

static void CheckEffects()
{
    var machine = new StateMachine<int, int, string>(5, (s, i) => i switch
    {
        0 => Decision<int, string>.Accept(s, "stay"),
        1 => Decision<int, string>.Reject("closed"),
        2 => Decision<int, string>.Accept(-1, "invalid"),
        _ => Decision<int, string>.Accept(6, "move")
    }, s => s >= 0);
    var graph = machine.Explore([0, 1, 2, 3], maxStates: 2);
    Require(graph.IsComplete && graph.StateCount == 2 && graph.TransitionCount == 8);
    Expect(graph.Always(s => s >= 0), Satisfied);
    Expect(graph.CanReach(s => s == 6), Satisfied, 3);
    Expect(graph.EveryStep((s, i, r) =>
    {
        if (!r.Accepted) Throws<InvalidOperationException>(() => _ = r.Effect);
        return i switch
        {
            0 => r.Accepted && r.State == s && r.Effect == "stay",
            1 => !r.Accepted && r.State == s && r.Error == "closed",
            2 => !r.Accepted && r.State == s && r.Error == "Invalid target state.",
            _ => r.Accepted && r.State == 6 && r.Effect == "move"
        };
    }), Satisfied);
    Expect(graph.EveryStep((s, _, r) => s != 6 || !r.Accepted || r.Effect != "stay"), Violated, 3, 0);
    Expect(graph.EveryStep((_, i, r) => i != 2 || r.Accepted), Violated, 2);
}

static void CheckEquality()
{
    var toggle = new StateMachine<Switch, int>(new(false),
        (s, _) => Decision<Switch>.Accept(new(!s.On)));
    var graph = toggle.Explore([7], maxStates: 2);
    Require(graph.IsComplete && graph.StateCount == 2 && graph.TransitionCount == 2);
    Expect(graph.CanReach(s => s.On), Satisfied, 7);
    Expect(graph.CanReachFromEveryState(s => !s.On), Satisfied);
}

static void CheckMemory()
{
    // A refusal changes only the observer. Never merge these two histories.
    var machine = new StateMachine<int, int>(0, (s, _) => Decision<int>.Reject("no"));
    var seen = machine.Explore([0], false, (_, _, result) => !result.Accepted, maxStates: 2);
    Require(seen.IsComplete && seen.StateCount == 2 && seen.TransitionCount == 2);
    Expect(seen.Always(s => !s.Memory), Violated, 0);
    Expect(seen.EveryStep((s, _, _) => !s.Memory), Violated, 0, 0);
    Expect(seen.CanReachFromEveryState(s => !s.Memory), Violated, 0);
    var cut = machine.Explore([0], false, (_, _, _) => true, maxStates: 1);
    Require(!cut.IsComplete);
    Expect(cut.Always(s => !s.Memory), Inconclusive);
    Throws<ArgumentNullException>(() => machine.Explore([0], "", (_, _, _) => null!, 1));

    var plan = new StateMachine<int, int, int>(0, (s, i) => i == 0
        ? Decision<int, int>.Reject("no") : Decision<int, int>.Accept(s, 7));
    var plans = plan.Explore([0, 1], 0, (last, _, r) => r.Accepted ? r.Effect : last, maxStates: 2);
    Expect(plans.CanReach(s => s.Memory == 7), Satisfied, 1);
    Expect(plans.EveryStep((s, _, r) => !r.Accepted || r.Effect != s.Memory), Violated, 1, 1);
}

static void CheckArgumentsAndExceptions()
{
    var machine = new StateMachine<int, string>(0, (_, i) => i == "ok"
        ? Decision<int>.Accept(0) : throw new ApplicationException());
    Throws<ArgumentNullException>(() => machine.Explore(null!, 1));
    Throws<ArgumentNullException>(() => machine.Explore([null!], 1));
    Throws<ArgumentException>(() => machine.Explore([], 1));
    Throws<ArgumentOutOfRangeException>(() => machine.Explore(["ok"], 0));
    Throws<ArgumentOutOfRangeException>(() => machine.Explore(["ok"], 1, 0));
    Throws<ApplicationException>(() => machine.Explore(["ok", "fail"], 1));
    var graph = machine.Explore(["ok", "fail"], maxStates: 1, maxTransitions: 1);
    Require(!graph.IsComplete && graph.TransitionCount == 1);
    Throws<ApplicationException>(() => graph.Always(_ => throw new ApplicationException()));
    Throws<ApplicationException>(() => graph.EveryStep((_, _, _) => throw new ApplicationException()));
    Throws<ArgumentNullException>(() => graph.CanReach(null!));
    Throws<ArgumentNullException>(() => graph.CanReachFromEveryState(null!));
}

static void Expect(CheckResult<int> result, Verdict expected, params int[] trace)
{
    if (result.Verdict != expected || !result.Trace.SequenceEqual(trace))
        throw new InvalidOperationException($"Expected {expected} [{string.Join(",", trace)}], "
            + $"got {result.Verdict} [{string.Join(",", result.Trace)}]");
}

static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? test = null)
{
    if (!condition) throw new InvalidOperationException(test);
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}

// Equal states are distinct instances. Unequal states collide.
sealed record Switch(bool On)
{
    public override int GetHashCode() => 0;
}
