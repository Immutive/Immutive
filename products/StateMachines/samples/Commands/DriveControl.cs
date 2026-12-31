using Immutive.StateMachines;

namespace CommandExamples;

internal enum Mode { Idle, Starting, Running, Stopping, Latched }
internal readonly record struct Drive(Mode Mode, int Ticket, long Trip = 0);

internal abstract record Signal;
internal sealed record StartRequested(int Ticket, long Trip = 0) : Signal;
internal sealed record Emergency : Signal;
internal sealed record Reset(long Trip) : Signal;
internal sealed record Started(int Ticket) : Signal;
internal sealed record Stopped(int Ticket) : Signal;

internal enum Motion { Start, Stop }
internal readonly record struct MotorCommand(Motion Motion, int Ticket);

internal static class DriveControl
{
    // A ticket identifies a run. Each emergency invalidates older reset and start authorizations.
    internal static readonly Transition<Drive, Signal, MotorCommand> Rules =
        new(new(Mode.Idle, 0), (s, e) => (s.Mode, e) switch
        {
            (Mode.Idle, StartRequested r) when r.Trip == s.Trip && r.Ticket > s.Ticket =>
                new(s with { Mode = Mode.Starting, Ticket = r.Ticket }, new MotorCommand(Motion.Start, r.Ticket)),
            (Mode.Starting, Started r) when r.Ticket == s.Ticket => new(s with { Mode = Mode.Running }),
            (_, Emergency) when s.Trip == long.MaxValue => Decision<Drive, MotorCommand>.Reject("Permanently latched"),
            (Mode.Idle or Mode.Latched, Emergency) => new(s with { Mode = Mode.Latched, Trip = s.Trip + 1 }),
            (Mode.Stopping, Emergency) => new(s with { Trip = s.Trip + 1 }),
            (Mode.Starting or Mode.Running, Emergency) =>
                new(s with { Mode = Mode.Stopping, Trip = s.Trip + 1 }, new MotorCommand(Motion.Stop, s.Ticket)),
            (Mode.Stopping, Stopped r) when r.Ticket == s.Ticket => new(s with { Mode = Mode.Latched }),
            (Mode.Latched, Reset r) when r.Trip == s.Trip && r.Trip < long.MaxValue => new(s with { Mode = Mode.Idle }),
            _ => Decision<Drive, MotorCommand>.Reject("Unavailable or stale")
        }, isValid: s => Enum.IsDefined(s.Mode) && s.Ticket >= 0 && s.Trip >= 0 &&
            (s.Ticket > 0 || s.Mode is Mode.Idle or Mode.Latched) &&
            (s.Trip > 0 || s.Mode is not (Mode.Stopping or Mode.Latched)) &&
            (s.Trip < long.MaxValue || s.Mode is Mode.Stopping or Mode.Latched));
}
