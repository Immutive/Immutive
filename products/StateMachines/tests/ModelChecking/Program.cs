using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Verification.Verdict;

CheckLimits();
CheckCommands();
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
    var transition = new Transition<int, int>(0, (s, i) => Choice(s, i) == 3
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
    var graph = transition.Explore(inputs, maxStates: reachable.Length, maxTransitions: 2 * reachable.Length);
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
        int before = -1, input = -1, state = transition.Initial;
        foreach (int item in result.Trace)
        {
            Require(item is 0 or 1);
            (before, input, state) = (state, item, transition.Step(state, item).State);
        }
        if (result.Verdict != expected || result.Trace.Length != (found ? shortest : 0)
            || (found && !matches(before, input, state)))
            throw new InvalidOperationException($"Table {table}, mask {mask}, {test} expected {expected} "
                + $"with length {(found ? shortest : 0)}, got {result.Verdict} [{string.Join(",", result.Trace)}]");
    }
}

static void CheckLimits()
{
    var count = new Transition<int, int>(0, (s, i) => Decision<int>.Accept(s + i));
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

static void CheckCommands()
{
    int evaluations = 0;
    var transition = new Transition<int, int, string>(5, (s, i) =>
    {
        evaluations++;
        return i switch
        {
            0 => Decision<int, string>.Accept(s, "stay"),
            1 => Decision<int, string>.Reject("closed"),
            2 => Decision<int, string>.Accept(-1, "invalid"),
            3 => new Decision<int, string>(6, "move", "notify", "move"),
            _ => new Decision<int, string>(s)
        };
    }, s => s >= 0);
    var graph = transition.Explore([0, 1, 2, 3, 4], maxStates: 2);
    Require(graph.IsComplete && graph.StateCount == 2 && graph.TransitionCount == 10);
    Expect(graph.Always(s => s >= 0), Satisfied);
    Expect(graph.CanReach(s => s == 6), Satisfied, 3);
    Expect(graph.EveryStep((s, i, r) => i switch
    {
        0 => r.Accepted && r.State == s && r.Commands is ["stay"],
        1 => !r.Accepted && r.State == s && r.Error == "closed" && r.Commands.IsEmpty,
        2 => !r.Accepted && r.State == s && r.Error == "Invalid target state." && r.Commands.IsEmpty,
        3 => r.Accepted && r.State == 6 && r.Commands is ["move", "notify", "move"],
        _ => r.Accepted && r.State == s && r.Commands.IsEmpty
    }), Satisfied);
    Expect(graph.EveryStep((_, i, r) => i != 2 || r.Accepted), Violated, 2);

    var observed = new List<(int, int, string)>();
    Expect(graph.EveryCommand((state, input, command) =>
    {
        observed.Add((state, input, command));
        return true;
    }), Satisfied);
    Require(observed.SequenceEqual([
        (5, 0, "stay"), (5, 3, "move"), (5, 3, "notify"), (5, 3, "move"),
        (6, 0, "stay"), (6, 3, "move"), (6, 3, "notify"), (6, 3, "move")]));
    Expect(graph.EveryCommand((s, _, c) => s != 6 || c != "notify"), Violated, 3, 3);
    Expect(graph.EveryCommand((s, _, c) => s != 6 || c != "stay"), Violated, 3, 0);
    Throws<ArgumentNullException>(() => graph.EveryCommand(null!));
    Throws<ApplicationException>(() => graph.EveryCommand((_, _, _) => throw new ApplicationException()));
    Require(evaluations == graph.TransitionCount);

    // All commands can satisfy a property even when every accepted step omits a required command.
    var silent = transition.Explore([1, 2, 4], maxStates: 1);
    Expect(silent.EveryCommand((_, _, _) => false), Satisfied);
    Expect(silent.EveryStep((_, _, r) => !r.Accepted || !r.Commands.IsEmpty), Violated, 4);

    var prefix = transition.Explore([0, 3], maxStates: 1);
    Require(!prefix.IsComplete && prefix.TransitionCount == 1);
    Expect(prefix.EveryCommand((_, _, c) => c == "stay"), Inconclusive);
    Expect(prefix.EveryCommand((_, _, c) => c != "stay"), Violated, 0);
}

static void CheckEquality()
{
    var toggle = new Transition<Switch, int>(new(false),
        (s, _) => Decision<Switch>.Accept(new(!s.On)));
    var graph = toggle.Explore([7], maxStates: 2);
    Require(graph.IsComplete && graph.StateCount == 2 && graph.TransitionCount == 2);
    Expect(graph.CanReach(s => s.On), Satisfied, 7);
    Expect(graph.CanReachFromEveryState(s => !s.On), Satisfied);
}

static void CheckMemory()
{
    // A refusal changes only the observer. Never merge these two histories.
    var transition = new Transition<int, int>(0, (s, _) => Decision<int>.Reject("no"));
    var seen = transition.Explore([0], false, (_, _, result) => !result.Accepted, maxStates: 2);
    Require(seen.IsComplete && seen.StateCount == 2 && seen.TransitionCount == 2);
    Expect(seen.Always(s => !s.Memory), Violated, 0);
    Expect(seen.EveryStep((s, _, _) => !s.Memory), Violated, 0, 0);
    Expect(seen.CanReachFromEveryState(s => !s.Memory), Violated, 0);
    var cut = transition.Explore([0], false, (_, _, _) => true, maxStates: 1);
    Require(!cut.IsComplete);
    Expect(cut.Always(s => !s.Memory), Inconclusive);
    Throws<ArgumentNullException>(() => transition.Explore([0], "", (_, _, _) => null!, 1));

    var plan = new Transition<int, int, int>(0, (s, i) => i == 0
        ? Decision<int, int>.Reject("no") : new Decision<int, int>(s, 7, 8));
    int observations = 0;
    int Remember(int last, int input, StepResult<int, int> result)
    {
        observations++;
        return result.Accepted ? result.Commands[0] : -1;
    }
    var plans = plan.Explore([0, 1], 0, Remember, maxStates: 3);
    Require(plans.IsComplete && plans.StateCount == 3 && plans.TransitionCount == 6);
    Expect(plans.CanReach(s => s.Memory == 7), Satisfied, 1);
    Expect(plans.EveryCommand((s, i, _) => s.State == 0 && i == 1), Satisfied);
    Expect(plans.EveryCommand((s, _, c) => c != s.Memory), Violated, 1, 1);
    Expect(plans.EveryCommand((s, _, c) => s.Memory != -1 || c != 8), Violated, 0, 1);
    Require(observations == plans.TransitionCount);
    var partial = plan.Explore([0, 1], 0, Remember, maxStates: 3, maxTransitions: 2);
    Expect(partial.EveryCommand((s, _, c) => s.Memory != -1 || c != 8), Inconclusive);
    Expect(partial.EveryCommand((_, _, c) => c != 8), Violated, 1);
}

static void CheckArgumentsAndExceptions()
{
    var transition = new Transition<int, string>(0, (_, i) => i == "ok"
        ? Decision<int>.Accept(0) : throw new ApplicationException());
    Throws<ArgumentNullException>(() => transition.Explore(null!, 1));
    Throws<ArgumentNullException>(() => transition.Explore([null!], 1));
    Throws<ArgumentException>(() => transition.Explore([], 1));
    Throws<ArgumentOutOfRangeException>(() => transition.Explore(["ok"], 0));
    Throws<ArgumentOutOfRangeException>(() => transition.Explore(["ok"], 1, 0));
    Throws<ApplicationException>(() => transition.Explore(["ok", "fail"], 1));
    var graph = transition.Explore(["ok", "fail"], maxStates: 1, maxTransitions: 1);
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
