using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using Trial;
using Usage;

internal static class Properties
{
    public static (CheckResult<ReportInput> Safety, CheckResult<ReportInput> Progress, int States, int Steps)
        Check(StateMachine<Report, ReportInput, Intent<Publication>> rules, int limit = 16)
    {
        // Independently remember whether an approval followed the last accepted edit.
        // Never use the implementation's Phase as the source of this fact.
        ReportInput[] inputs = [new Edit("B"), new Approve(), new Publish("社内")];
        var model = rules.Explore(inputs,
            initialMemory: false,
            remember: (approved, input, step) => !step.Accepted ? approved : input switch
            {
                Edit => false,
                Approve => true,
                _ => approved
            },
            maxStates: limit);

        var safety = model.EveryStep((before, input, step) =>
        {
            if (!step.Accepted) return step.State == before.State;
            if (input is not Publish p) return step.Effect.Kind == IntentKind.Local;
            return before.Memory && step.State.Phase == Phase.Published
                && step.Effect.Kind == IntentKind.Send
                && step.Effect.Value == new Publication(p.Destination, before.State.Content);
        });
        var progress = model.CanReachFromEveryState(s => s.State.Phase == Phase.Published);
        return (safety, progress, model.StateCount, model.TransitionCount);
    }
}
