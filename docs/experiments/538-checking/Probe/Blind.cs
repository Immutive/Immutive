using Immutive.StateMachines.Verification;
using static Proposal;
using static Immutive.StateMachines.Verification.Verdict;

enum Command { Approve, Edit, Publish }

internal static class Blind
{
    // Same requirements as samples/Verification. Treat the state representation as opaque.
    internal static void Run()
    {
        var report = Create();
        var model = report.Explore(Enum.GetValues<Command>(), initialMemory: false,
            remember: (approved, input, step) => step.Accepted ? input == Command.Approve : approved,
            maxStates: 6);
        var publish = model.CanReach(s => Published(s.State));
        var recovery = model.CanReachFromEveryState(s => Published(s.State));
        var safety = model.EveryStep((before, input, step) =>
        {
            bool publishing = step.Accepted && input == Command.Publish;
            bool entersPublished = !Published(before.State) && Published(step.State);
            return entersPublished == publishing && (!publishing || before.Memory);
        });
        var availability = model.EveryStep((before, input, step) =>
        {
            if (Published(before.State)) return !step.Accepted;
            bool allowed = input switch
            {
                Command.Edit => true,
                Command.Approve => !before.Memory,
                Command.Publish => before.Memory,
                _ => false
            };
            return step.Accepted == allowed;
        });
        if (!model.IsComplete || Published(report.Initial) || publish.Verdict != Satisfied ||
            !publish.Trace.SequenceEqual([Command.Approve, Command.Publish]) ||
            recovery.Verdict != Satisfied || safety.Verdict != Satisfied || availability.Verdict != Satisfied)
            throw new InvalidOperationException($"{publish}, {recovery}, {safety}, {availability}");
        Console.WriteLine($"Blind proposal: {model.StateCount} states, {model.TransitionCount} steps, " +
            $"safety={safety.Verdict}, availability={availability.Verdict}, recovery={recovery.Verdict}");
    }
}
