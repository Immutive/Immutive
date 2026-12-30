using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

internal static class MissingInput
{
    private enum Command { Approve, Edit, Publish }
    private enum Phase { Draft, Approved, Published }

    internal static void Run()
    {
        // The stale-approval defect is invisible if Edit is never supplied.
        var stale = new StateMachine<Phase, Command>(Phase.Draft, (state, input) => (state, input) switch
        {
            (Phase.Draft, Command.Approve) => Decision<Phase>.Accept(Phase.Approved),
            (Phase.Approved, Command.Publish) => Decision<Phase>.Accept(Phase.Published),
            (not Phase.Published, Command.Edit) => Decision<Phase>.Accept(state),
            _ => Decision<Phase>.Reject("Not available")
        });
        CheckResult<Command> Check(Command[] inputs)
        {
            var graph = stale.Explore(inputs, initialMemory: false, maxStates: 6,
                remember: (approved, input, result) => result.Accepted ? input == Command.Approve : approved);
            if (!graph.IsComplete || graph.CanReach(s => s.State == Phase.Published).Verdict != Verdict.Satisfied)
                throw new InvalidOperationException();
            return graph.EveryStep((before, input, result) =>
                input != Command.Publish || !result.Accepted || before.Memory);
        }

        var omitted = Check([Command.Approve, Command.Publish]);
        var full = Check(Enum.GetValues<Command>());
        if (omitted.Verdict != Verdict.Satisfied || full.Verdict != Verdict.Violated ||
            !full.Trace.SequenceEqual([Command.Approve, Command.Edit, Command.Publish]))
            throw new InvalidOperationException();
        Console.WriteLine($"Closed graphs, without Edit={omitted.Verdict}, with Edit={full.Verdict}");
    }
}
