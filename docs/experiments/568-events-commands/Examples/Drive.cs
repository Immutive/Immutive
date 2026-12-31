namespace Trial;

public enum Mode { Idle, Starting, Running, Stopping, Latched }
public readonly record struct Drive(Mode Mode, int Ticket);

public abstract record Signal;
public sealed record StartRequested(int Ticket) : Signal;
public sealed record Emergency : Signal;
public sealed record Reset : Signal;
public sealed record Started(int Ticket) : Signal;
public sealed record Stopped(int Ticket) : Signal;

public enum Motion { Start, Stop }
public readonly record struct MotorCommand(Motion Motion, int Ticket);

public static class DriveControl
{
    public static readonly Machine<Drive, Signal, MotorCommand> Machine =
        new(new(Mode.Idle, 0), Decide, Valid);

    public static bool Valid(Drive s) => Enum.IsDefined(s.Mode) &&
        (s.Ticket > 0 || (s.Ticket == 0 && s.Mode is Mode.Idle or Mode.Latched));

    public static Transition<Drive, MotorCommand> Decide(Drive s, Signal e) => (s.Mode, e) switch
    {
        (Mode.Idle, StartRequested r) when r.Ticket > s.Ticket =>
            new(new(Mode.Starting, r.Ticket), new MotorCommand(Motion.Start, r.Ticket)),
        (Mode.Starting, Started r) when r.Ticket == s.Ticket =>
            new(s with { Mode = Mode.Running }),
        (Mode.Idle, Emergency) => new(s with { Mode = Mode.Latched }),
        (Mode.Starting or Mode.Running, Emergency) =>
            new(s with { Mode = Mode.Stopping }, new MotorCommand(Motion.Stop, s.Ticket)),
        (Mode.Stopping, Stopped r) when r.Ticket == s.Ticket =>
            new(s with { Mode = Mode.Latched }),
        (Mode.Latched, Reset) => new(s with { Mode = Mode.Idle }),
        _ => Transition<Drive, MotorCommand>.Reject("Unavailable or stale")
    };
}
