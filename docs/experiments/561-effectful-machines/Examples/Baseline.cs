using Immutive.StateMachines;
using static Trial.ReportCommand;
using static Trial.DeviceCommand;

namespace Trial;

// Handwritten decisions with the same tagged local/send result and Step checks.
static class Baseline
{
    internal static readonly StateMachine<Document,ReportCommand,Intent<PublishReport>> Reports =
        new(new(Phase.Draft, Copy.A), (s, input) => (s.Phase, input) switch
        {
            (not Phase.Published, EditA or EditB) =>
                Decision<Document,Intent<PublishReport>>.Accept(
                    new(Phase.Draft, input == EditA ? Copy.A : Copy.B), Intent<PublishReport>.Local),
            (Phase.Draft, Approve) =>
                Decision<Document,Intent<PublishReport>>.Accept(
                    s with { Phase = Phase.Approved }, Intent<PublishReport>.Local),
            (Phase.Approved, Publish) =>
                Decision<Document,Intent<PublishReport>>.Accept(
                    s with { Phase = Phase.Published }, Intent<PublishReport>.Send(new(s.Copy))),
            _ => Decision<Document,Intent<PublishReport>>.Reject("Unavailable")
        });

    internal static readonly StateMachine<Station,DeviceCommand,Intent<StartMotor>> Device =
        new(new(Mode.Idle, 0), (s, input) => (s.Mode, input) switch
        {
            (Mode.Idle, Prepare) when s.Ticket < 2 => Local(new(Mode.Waiting, s.Ticket + 1)),
            (Mode.Waiting or Mode.Ready, Cancel) => Local(new(Mode.Idle, s.Ticket)),
            (Mode.Waiting, Ready1) when s.Ticket == 1 => Local(new(Mode.Ready, 1)),
            (Mode.Waiting, Ready2) when s.Ticket == 2 => Local(new(Mode.Ready, 2)),
            (Mode.Ready, Start) => Decision<Station,Intent<StartMotor>>.Accept(
                new(Mode.Running, s.Ticket), Intent<StartMotor>.Send(new(s.Ticket))),
            _ => Decision<Station,Intent<StartMotor>>.Reject("Unavailable")
        });

    static Decision<Station,Intent<StartMotor>> Local(Station next) =>
        Decision<Station,Intent<StartMotor>>.Accept(next, Intent<StartMotor>.Local);
}
