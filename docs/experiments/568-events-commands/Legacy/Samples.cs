namespace Trial.Legacy;

using static Trial.Legacy.ReportCommand;
using static Trial.Legacy.DeviceCommand;

public enum Copy { A, B }
public enum Phase { Draft, Approved, Published }
public enum ReportCommand { EditA, EditB, Approve, Publish }
public readonly record struct Document(Phase Phase, Copy Copy);
public readonly record struct PublishReport(Copy Copy);

public enum Mode { Idle, Waiting, Ready, Running }
public enum DeviceCommand { Prepare, Cancel, Ready1, Ready2, Start }
public readonly record struct Station(Mode Mode, int Ticket);
public readonly record struct StartMotor(int Ticket);

public static class Samples
{
    public static bool Valid(Document s) => Enum.IsDefined(s.Phase) && Enum.IsDefined(s.Copy);
    public static bool Valid(Station s) => s.Mode switch
    {
        Mode.Idle => s.Ticket is >= 0 and <= 2,
        Mode.Waiting or Mode.Ready or Mode.Running => s.Ticket is 1 or 2,
        _ => false
    };

    public static readonly Spec<Document, ReportCommand, PublishReport> Reports =
        Machine.Define<Document, ReportCommand, PublishReport>(new(Phase.Draft, Copy.A), Valid)
            .On(EditA, Editable, _ => new(Phase.Draft, Copy.A))
            .On(EditB, Editable, _ => new(Phase.Draft, Copy.B))
            .On(Approve, s => s.Phase == Phase.Draft, s => s with { Phase = Phase.Approved })
            .On(Publish, s => s.Phase == Phase.Approved, s => s with { Phase = Phase.Published },
                effect: next => new PublishReport(next.Copy));

    static bool Editable(Document s) => s.Phase != Phase.Published;

    public static readonly Spec<Station, DeviceCommand, StartMotor> Device =
        Machine.Define<Station, DeviceCommand, StartMotor>(new(Mode.Idle, 0), Valid)
            .On(Prepare, s => s.Mode == Mode.Idle && s.Ticket < 2, s => new(Mode.Waiting, s.Ticket + 1))
            .On(Cancel, s => s.Mode is Mode.Waiting or Mode.Ready, s => new(Mode.Idle, s.Ticket))
            .On(Ready1, s => s == new Station(Mode.Waiting, 1), s => new(Mode.Ready, 1))
            .On(Ready2, s => s == new Station(Mode.Waiting, 2), s => new(Mode.Ready, 2))
            .On(Start, s => s.Mode == Mode.Ready, s => s with { Mode = Mode.Running },
                effect: next => new StartMotor(next.Ticket));
}
