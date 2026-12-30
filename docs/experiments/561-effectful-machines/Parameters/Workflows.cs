using System.Text.Json.Serialization;
using Trial;

namespace Usage;

// Stable type discriminators for FileJournal. Change the operation definition on schema changes.
[JsonDerivedType(typeof(Edit), "edit")]
[JsonDerivedType(typeof(Approve), "approve")]
[JsonDerivedType(typeof(Publish), "publish")]
public abstract record ReportInput;
public sealed record Edit(string Content) : ReportInput;
public sealed record Approve : ReportInput;
public sealed record Publish(string Destination) : ReportInput;
public sealed record Report(Phase Phase, string Content);
public sealed record Publication(string Destination, string Content);

[JsonDerivedType(typeof(Prepare), "prepare")]
[JsonDerivedType(typeof(Cancel), "cancel")]
[JsonDerivedType(typeof(Ready), "ready")]
[JsonDerivedType(typeof(Start), "start")]
public abstract record DeviceInput;
public sealed record Prepare : DeviceInput;
public sealed record Cancel : DeviceInput;
public sealed record Ready(int Ticket) : DeviceInput;
public sealed record Start : DeviceInput;

public static class Workflows
{
    public static readonly Commands<Report,ReportInput,Publication> Reports =
        Machine.Commands<Report,ReportInput,Publication>(new(Phase.Draft, "A"),
            s => Enum.IsDefined(s.Phase) && !string.IsNullOrWhiteSpace(s.Content))
        .On<Edit>((s, _) => s.Phase != Phase.Published, (_, e) => new(Phase.Draft, e.Content))
        .On<Approve>((s, _) => s.Phase == Phase.Draft, (s, _) => s with { Phase = Phase.Approved })
        .On<Publish>((s, p) => s.Phase == Phase.Approved && !string.IsNullOrWhiteSpace(p.Destination),
            (s, _) => s with { Phase = Phase.Published },
            effect: (next, p) => new Publication(p.Destination, next.Content));

    public static Commands<Station,DeviceInput,StartMotor> Device(int limit) =>
        Machine.Commands<Station,DeviceInput,StartMotor>(new(Mode.Idle, 0),
            s => Enum.IsDefined(s.Mode) && s.Ticket >= (s.Mode == Mode.Idle ? 0 : 1) && s.Ticket <= limit)
        .On<Prepare>((s, _) => s.Mode == Mode.Idle && s.Ticket < limit, (s, _) => new(Mode.Waiting, s.Ticket+1))
        .On<Cancel>((s, _) => s.Mode is Mode.Ready or Mode.Waiting, (s, _) => new(Mode.Idle, s.Ticket))
        .On<Ready>((s, r) => s.Mode == Mode.Waiting && s.Ticket == r.Ticket,
            (s, _) => s with { Mode = Mode.Ready })
        .On<Start>((s, _) => s.Mode == Mode.Ready, (s, _) => s with { Mode = Mode.Running },
            effect: (next, _) => new StartMotor(next.Ticket));
}
