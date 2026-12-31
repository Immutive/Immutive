using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Verification.Verdict;

namespace CommandChecks;

internal static class Program
{
    private static void Main()
    {
        History();
        ReportChecks.Run();
        DriveChecks.Run();
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // A trace from exploration must distinguish the two actual Handle callers.
    internal static void Replay<S, E, C>(Transition<S, E, C> original, Transition<S, E, C> changed,
        IEnumerable<E> trace, string label) where S : notnull where E : notnull where C : notnull
    {
        var control = original.Start();
        var candidate = changed.Start();
        bool different = false;
        foreach (var e in trace)
        {
            var expected = control.Handle(e);
            var before = candidate.Current;
            var step = changed.Step(before.State, e);
            var actual = candidate.Handle(e);
            Require(actual.Accepted == step.Accepted && actual.Error == step.Error &&
                actual.Version == before.Version + (step.Accepted ? 1 : 0) &&
                EqualityComparer<S>.Default.Equals(actual.State, step.State) &&
                actual.Commands.SequenceEqual(step.Commands), $"Step and Handle differ: {label}");
            different |= expected.Accepted != actual.Accepted ||
                !EqualityComparer<S>.Default.Equals(expected.State, actual.State) ||
                !expected.Commands.SequenceEqual(actual.Commands);
        }
        Require(different, $"Trace failed to distinguish {label}");
        Console.WriteLine($"  {label}: {string.Join(" -> ", trace)}");
    }

    private enum Input { Ignore, Mark, Send }

    private static void History()
    {
        var rule = new Transition<int, Input, int>(0, (state, e) => e switch
        {
            Input.Mark => Decision.Reject("Marked"),
            Input.Send => Decision.Accept(state, 0, 1),
            _ => Decision.Accept(state)
        });
        var events = Enum.GetValues<Input>();
        // All inputs lead to one state. Remembering a refusal doubles the state space.
        var graph = rule.Explore(events, maxStates: 1);
        Require(graph.IsComplete && graph.EveryCommand((_, _, c) => c == 0).Trace is [Input.Send],
            "Skipped the second command");
        var prior = rule.Explore(events, initialMemory: false,
            remember: (sent, _, step) => sent || !step.Commands.IsEmpty, maxStates: 2);
        Require(prior.EveryCommand((before, _, _) => !before.Memory).Trace is [Input.Send, Input.Send],
            "The current command was counted in its own history");
        foreach (int limit in new[] { 1, 2 })
        {
            var history = rule.Explore(events, initialMemory: false,
                remember: (seen, e, _) => seen || e == Input.Mark, maxStates: limit);
            var check = history.EveryCommand((before, _, c) => !before.Memory || c == 0);
            Require(limit == 1 ? check.Verdict == Inconclusive :
                check.Verdict == Violated && check.Trace is [Input.Mark, Input.Send], "Lost a converging history");
        }
        Require(rule.Explore([Input.Ignore], maxStates: 1).EveryCommand((_, _, _) => false).Verdict == Satisfied &&
            rule.Explore(events, maxStates: 1, maxTransitions: 1).EveryCommand((_, _, _) => true).Verdict == Inconclusive,
            "No commands and unfinished exploration were conflated");
    }
}
