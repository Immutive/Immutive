using Immutive.StateMachines;
using Trial;
using ReportChange = Immutive.StateMachines.Decision<Usage.Report,Trial.Intent<Usage.Publication>>;
using DeviceChange = Immutive.StateMachines.Decision<Trial.Station,Trial.Intent<Trial.StartMotor>>;

namespace Usage;

internal static class Handwritten
{
    static bool Valid(Report s) => Enum.IsDefined(s.Phase) && !string.IsNullOrWhiteSpace(s.Content);
    static bool Valid(Station s, int limit) =>
        Enum.IsDefined(s.Mode) && s.Ticket >= (s.Mode == Mode.Idle ? 0 : 1) && s.Ticket <= limit;

    internal static readonly StateMachine<Report,ReportInput,Intent<Publication>> Reports =
        new(new(Phase.Draft, "A"), (s, input) => (s.Phase, input) switch
        {
            (not Phase.Published, Edit e) => ReportChange.Accept(new(Phase.Draft, e.Content), Intent<Publication>.Local),
            (Phase.Draft, Approve) => ReportChange.Accept(s with { Phase = Phase.Approved }, Intent<Publication>.Local),
            (Phase.Approved, Publish p) when !string.IsNullOrWhiteSpace(p.Destination) =>
                Send(s with { Phase = Phase.Published }, p.Destination),
            _ => ReportChange.Reject("Unavailable")
        }, Valid);
    static ReportChange Send(Report next, string destination) => Valid(next) ?
        ReportChange.Accept(next, Intent<Publication>.Send(new(destination, next.Content))) :
        ReportChange.Reject("Invalid target state.");

    internal static StateMachine<Station,DeviceInput,Intent<StartMotor>> Device(int limit) =>
        new(new(Mode.Idle, 0), (s, input) => (s.Mode, input) switch
        {
            (Mode.Idle, Prepare) when s.Ticket < limit => Local(new(Mode.Waiting, s.Ticket + 1)),
            (Mode.Waiting or Mode.Ready, Cancel) => Local(new(Mode.Idle, s.Ticket)),
            (Mode.Waiting, Ready r) when r.Ticket == s.Ticket => Local(new(Mode.Ready, s.Ticket)),
            (Mode.Ready, Start) when Valid(new(Mode.Running, s.Ticket), limit) =>
                DeviceChange.Accept(new(Mode.Running, s.Ticket), Intent<StartMotor>.Send(new(s.Ticket))),
            _ => DeviceChange.Reject("Unavailable")
        }, s => Valid(s, limit));
    static DeviceChange Local(Station next) => DeviceChange.Accept(next, Intent<StartMotor>.Local);
}
