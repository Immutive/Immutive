using Immutive.StateMachines.Verification;

namespace Trial;

internal static class ReportModel
{
    // Independent outcomes. No decision table, target constructors or Phase.Approved check.
    private static CheckResult<Input> Approval(Observations<Report,Input,Publication> model) =>
        model.TrackLast((e, result) => result.Accepted && e is Approve or Edit or Withdraw)
             .EveryCommand((last, command) => last is { Event: Approve }
                 && command.Text == last.Before.Text);

    internal static bool Routing(Report _, Input e, Step<Report,Publication> result) =>
        result.Accepted && e is Publish request
            ? result.Commands is [var c] && c.Id == request.Id && c.Destination == request.Destination
            : result.Commands.IsEmpty;

    internal static bool Correlation(Report s, Input e, Step<Report,Publication> result) =>
        !result.Accepted || e is not Delivered reply || reply.Id == s.LastId;

    internal static bool Complete(Report state) => state.Phase == Phase.Published;

    internal static (string Name, CheckResult<Input> Check)[] Requirements(
        Observations<Report,Input,Publication> model, Text alternative) =>
    [
        ("approval", Approval(model)),
        ("routing", model.EveryStep(Routing)),
        ("correlation", model.EveryStep(Correlation)),
        ("path", model.CanReachFromEveryState(Complete)),
        ("content", model.CanReach(s => Complete(s) && s.Text == alternative))
    ];

    // Added after examining the missed faults. Compare possibilities, not a second decision table.
    internal static (string Name, CheckResult<Input> Check)[] AdditionalRequirements(
        Machine<Report,Input,Publication> machine, Observations<Report,Input,Publication> model) =>
    [
        ("initial access", model.EveryStep((_, e, r) =>
            e is not Edit || !r.Accepted || machine.Step(machine.Initial, e).Accepted)),
        ("terminal", model.EveryStep((s, _, r) => !Complete(s) || !r.Accepted)),
        ("stable", model.EveryStep((s, _, r) => s.Phase != Phase.Publishing || r.State.Text == s.Text))
    ];
}
