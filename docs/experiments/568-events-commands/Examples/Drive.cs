namespace Trial;

public enum Mode { Idle, Starting, Running, Stopping, Latched }
public readonly record struct Drive(Mode Mode, int Ticket, long Trip = 0);

public abstract record Signal;
public sealed record StartRequested(int Ticket, long Trip = 0) : Signal;
public sealed record Emergency : Signal;
public sealed record Reset(long Trip) : Signal;
public sealed record Started(int Ticket) : Signal;
public sealed record Stopped(int Ticket) : Signal;

public enum Motion { Start, Stop }
public readonly record struct MotorCommand(Motion Motion, int Ticket);

public static class DriveControl
{
    public static readonly Machine<Drive, Signal, MotorCommand> Machine =
        new(new(Mode.Idle, 0), Decide, Valid);

    public static bool Valid(Drive s) =>
        Enum.IsDefined(s.Mode) && s.Ticket >= 0 && s.Trip >= 0 &&
        (s.Ticket > 0 || s.Mode is Mode.Idle or Mode.Latched) &&
        (s.Trip > 0 || s.Mode is not (Mode.Stopping or Mode.Latched)) &&
        (s.Trip != long.MaxValue || s.Mode is Mode.Stopping or Mode.Latched);

    public static Transition<Drive, MotorCommand> Decide(Drive s, Signal e) => (s.Mode, e) switch
    {
        (Mode.Idle, StartRequested r) when r.Trip == s.Trip && r.Ticket > s.Ticket =>
            new(s with { Mode = Mode.Starting, Ticket = r.Ticket }, new MotorCommand(Motion.Start, r.Ticket)),
        (Mode.Starting, Started r) when r.Ticket == s.Ticket =>
            new(s with { Mode = Mode.Running }),
        // Each emergency invalidates old reset and start authorizations, even while stopped.
        (_, Emergency) when s.Trip == long.MaxValue => Transition<Drive, MotorCommand>.Reject("Permanently latched"),
        (Mode.Idle or Mode.Latched, Emergency) => new(s with { Mode = Mode.Latched, Trip = s.Trip + 1 }),
        (Mode.Stopping, Emergency) => new(s with { Trip = s.Trip + 1 }),
        (Mode.Starting or Mode.Running, Emergency) =>
            new(s with { Mode = Mode.Stopping, Trip = s.Trip + 1 }, new MotorCommand(Motion.Stop, s.Ticket)),
        (Mode.Stopping, Stopped r) when r.Ticket == s.Ticket =>
            new(s with { Mode = Mode.Latched }),
        (Mode.Latched, Reset r) when r.Trip == s.Trip && r.Trip < long.MaxValue =>
            new(s with { Mode = Mode.Idle }),
        _ => Transition<Drive, MotorCommand>.Reject("Unavailable or stale")
    };
}
