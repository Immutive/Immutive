using static Immutive.StateMachines.Verification.Verdict;

namespace Trial;

internal static class Contracts
{
    private static void Require(bool holds, string subject)
    {
        if (!holds) throw new Exception(subject);
    }

    private enum Action { Ignore, Mark, Send }

    // The state is constant. Looking at one shortest prefix per state loses the only violation.
    public static void Run()
    {
        int evaluations = 0;
        var machine = new Machine<int,Action,int>(0, (s, e) =>
        {
            ++evaluations; // test instrumentation only
            return e switch
            {
                Action.Mark => Transition<int,int>.Reject("Invalid target state"),
                Action.Send => new(s, 0, 1),
                _ => new(s)
            };
        });
        var model = machine.Explore();
        var history = model.TrackLast((e, _) => e == Action.Mark);
        var counterexample = history.EveryCommand((last, c) => last == null || c == 0);
        Require(counterexample.Verdict == Violated &&
            counterexample.Trace is [Action.Mark, Action.Send], "refusal, same state, second command");
        Require(model.TrackLast((e, _) => e == Action.Send)
            .EveryCommand((last, _) => last == null).Trace is [Action.Send, Action.Send], "strictly prior");
        Require(model.EveryCommand((s, e, c) => c == 0).Trace is [Action.Send], "batch quantification");
        Require(model.Diagnostics is { IsComplete: true, AcceptedTransitions: 2, Commands: 2,
            ConstraintRejections: 0, NeverAccepted: [Action.Mark] }, "computed feedback or error text");
        Require(evaluations == 3, "observer reran a transition");
        var small = machine.Explore(maxStates: 1);
        Require(small.IsComplete && small.TrackLast((e, _) => e == Action.Mark)
            .EveryCommand((_, _) => true).Verdict == Inconclusive, "product bound");
        var partial = machine.Explore(maxTransitions: 1);
        Require(!partial.IsComplete && partial.Diagnostics.NeverAccepted.IsEmpty &&
            partial.Diagnostics.NoAcceptedEvent.IsEmpty && partial.Diagnostics.NoChangeOrCommand.IsEmpty &&
            partial.EveryCommand((_, _, _) => true).Verdict == Inconclusive &&
            partial.TrackLast((_, _) => true).EveryCommand((_, _) => true).Verdict == Inconclusive,
            "partial input coverage");
        var quiet = machine.Explore([Action.Ignore]);
        Require(quiet.Diagnostics.NoChangeOrCommand is [0] && quiet.Diagnostics.Commands == 0 &&
            quiet.EveryCommand((_, _, _) => false).Verdict == Satisfied, "vacuity");
        var filter = new Machine<int, bool, int>(0, (s, _) => new(s + 1, 42), s => s < 1);
        var rejected = filter.Explore([true]);
        Require(rejected.Diagnostics is { NoAcceptedEvent: [0], FirstConstraintTrace: [true],
            ConstraintRejections: 1, Commands: 0 }, "filtered proposal");
        // Fail closed on an insufficient queue bound. No silent loss of actions.
        try
        {
            machine.CompletionPath([Action.Send], _ => Action.Ignore, _ => true, false, capacity: 1);
            throw new Exception("Queue overflow silently accepted");
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Response bound", StringComparison.Ordinal)) { }
        Console.WriteLine("Contracts: converged paths, rejected event, prior occurrence, second command, " +
            "cached rules, typed constraint vs rejection, vacuity, state/edge/product/queue limits OK.");
    }
}
