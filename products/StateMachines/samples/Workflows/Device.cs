using System.Text;
using Immutive.StateMachines;
using static Immutive.StateMachines.Decision;

namespace Workflows;

// Simulated linear actuator. Hardware would also need its own live safety interlock.
internal static class Device
{
    internal readonly record struct Axis(int Position, int TravelLimit);
    internal readonly record struct Move(int Target, int Speed, bool GuardClosed);
    internal readonly record struct Motion(int From, int To, int Speed);

    internal static readonly Transition<Axis, Move, Motion> Transition = new(new(0, 100), Plan,
        axis => axis.Position >= 0 && axis.Position <= axis.TravelLimit);

    private static Decision<Axis, Motion> Plan(Axis axis, Move move)
    {
        if (!move.GuardClosed || move.Speed is < 1 or > 25)
            return Reject("Close the guard and choose speed 1 through 25.");
        return Accept(axis with { Position = move.Target },
            new Motion(axis.Position, move.Target, move.Speed));
    }

    internal static string Simulate(Motion motion)
    {
        var trace = new StringBuilder("tick,position\n");
        int position = motion.From;
        for (int tick = 0; ; tick++)
        {
            trace.Append(FormattableString.Invariant($"{tick},{position}\n"));
            if (position == motion.To) return trace.ToString();
            position += Math.Clamp(motion.To - position, -motion.Speed, motion.Speed);
        }
    }
}
