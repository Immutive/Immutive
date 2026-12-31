using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Verification.Verdict;
using Controller = Trial.Machine<Trial.Drive, Trial.Signal, Trial.MotorCommand>;

namespace Trial;

internal static class DriveChecks
{
    private enum Defect { None, IgnoreIdleStop, IgnoreTicket, IgnoreStopTicket, IgnoreTrip }
    private static readonly Signal[] Events =
    [
        new StartRequested(1), new StartRequested(2), new Emergency(),
        new StartRequested(1, 1), new StartRequested(2, 1), new Reset(1),
        new Started(1), new Started(2), new Stopped(1), new Stopped(2)
    ];

    // Same input faults and trip cutoff as Plant.Input/Next, without a delivery model.
    // An ignored input is visible to the observer even though the controller did nothing.
    private static Controller Bounded(Defect bug, Drive? initial = null) =>
        new(initial ?? DriveControl.Machine.Initial, (before, input) =>
        {
            if (input is Emergency && before.Trip >= 2)
                return Transition<Drive, MotorCommand>.Reject("Outside trip bound");
            if (bug == Defect.IgnoreIdleStop && input is Emergency && before.Mode == Mode.Idle)
                return Transition<Drive, MotorCommand>.Reject("Ignored");
            if (bug == Defect.IgnoreTicket && input is Started && before.Mode == Mode.Starting)
                input = new Started(before.Ticket);
            if (bug == Defect.IgnoreStopTicket && input is Stopped && before.Mode == Mode.Stopping)
                input = new Stopped(before.Ticket);
            if (bug == Defect.IgnoreTrip && input is Reset && before.Mode == Mode.Latched)
                input = new Reset(before.Trip);
            var actual = DriveControl.Machine.Step(before, input);
            return actual.Accepted ? new(actual.State, actual.Commands) :
                Transition<Drive, MotorCommand>.Reject(actual.Error!);
        });

    private static bool Correlated(Drive before, Signal input, Step<Drive, MotorCommand> step) =>
        !step.Accepted || (input is not Started start || start.Ticket == before.Ticket) &&
            (input is not Stopped stop || stop.Ticket == before.Ticket) &&
            (input is not Reset reset || reset.Trip == before.Trip);

    private static bool Latched(Drive state) => state.Mode == Mode.Latched;

    public static void Run()
    {
        Console.WriteLine("Drive alone: tickets 1/2, start trips 0/1, reset 1, at most two recorded trips. " +
            "Replies can name unissued tickets. No delivery, actuator or timing guarantees.");
        Check("reference", Defect.None);
        Check("ignore idle emergency", Defect.IgnoreIdleStop);
        Check("ignore ticket", Defect.IgnoreTicket);
        Check("ignore stop ticket", Defect.IgnoreStopTicket);
        Check("ignore trip", Defect.IgnoreTrip);
        foreach (var loss in new[] { false, true })
        {
            var path = Bounded(Defect.None).CompletionPath(Events.Where(e => e is not (Started or Stopped)),
                c => c.Motion == Motion.Start ? new Started(c.Ticket) : new Stopped(c.Ticket),
                Latched, loss, capacity: 2);
            if (path.Verdict != (loss ? Violated : Satisfied)) throw new Exception("FIFO drive path");
            Console.WriteLine($"  FIFO loss={loss} latch path={path.Verdict} [{string.Join(" -> ", path.Trace)}]");
        }
    }

    private static void Check(string name, Defect bug)
    {
        var machine = Bounded(bug);
        var model = machine.Explore(Events, maxStates: 256);
        var starts = model.EveryCommand((before, input, command) => command.Motion != Motion.Start ||
            input is StartRequested request && command.Ticket == request.Ticket && request.Trip == before.Trip);
        var stops = model.TrackLast((e, step) => step.Accepted && e is StartRequested).EveryCommand((last, command) =>
            command.Motion != Motion.Stop || last?.Event is StartRequested request && command.Ticket == request.Ticket);
        var replies = model.EveryStep(Correlated);

        // Only an accepted reset clears the inhibition. Even a refused emergency sets it.
        var acceptedOnly = model.TrackLast((e, step) => step.Accepted && e is Emergency or Reset).EveryCommand((last, command) =>
            command.Motion != Motion.Start || last?.Event is not Emergency);
        var inhibition = model.TrackLast((input, step) => input is Emergency || input is Reset && step.Accepted)
            .EveryCommand((last, command) => command.Motion != Motion.Start || last?.Event is not Emergency);
        var path = model.CanReachFromEveryState(Latched);
        var witness = model.CanReach(s => s.Mode == Mode.Stopping);
        var actions = Replay(machine, witness).Commands;
        if (!model.IsComplete || starts.Verdict != Satisfied || stops.Verdict != Satisfied ||
            acceptedOnly.Verdict != Satisfied || witness.Verdict != Satisfied ||
            !actions.Any(c => c.Motion == Motion.Start) || !actions.Any(c => c.Motion == Motion.Stop))
            throw new Exception($"Missing drive coverage or wrong command identity: {name}");

        Console.WriteLine($"  {name}: {model.StateCount} states, {model.TransitionCount} steps, " +
            $"command IDs OK, replies={replies.Verdict}, accepted-only={acceptedOnly.Verdict}, " +
            $"all emergencies={inhibition.Verdict}, latch path={path.Verdict}");
        Verify("reply", replies, bug is Defect.IgnoreTicket or Defect.IgnoreStopTicket or Defect.IgnoreTrip,
            (_, replay) => replay.WrongReply);
        Verify("inhibition", inhibition, bug == Defect.IgnoreIdleStop, (_, replay) => replay.UnsafeStart);
        Verify("no latch path", path, bug is Defect.IgnoreIdleStop or Defect.IgnoreTrip, NoLatchPath);

        void Verify(string label, CheckResult<Signal> result, bool expected, Func<Defect, ReplayResult, bool> fails)
        {
            if (result.Verdict != (expected ? Violated : Satisfied)) throw new Exception($"{name}: {label}");
            if (!expected) return;
            var bad = Replay(machine, result);
            var fixedRun = Replay(Bounded(Defect.None), result);
            if (!fails(bug, bad) || fails(Defect.None, fixedRun)) throw new Exception($"Replay failed: {name}, {label}");
            Console.WriteLine($"    replay {label}: {string.Join(" -> ", result.Trace)} " +
                $"[fault: {bad.State}, reference: {fixedRun.State}]");
        }
    }

    private sealed record ReplayResult(Drive State, bool WrongReply, bool UnsafeStart, List<MotorCommand> Commands);

    private static bool NoLatchPath(Defect fault, ReplayResult replay)
    {
        var path = Bounded(fault, replay.State).Explore(Events, maxStates: 256).CanReach(Latched);
        if (path.Verdict == Inconclusive) throw new Exception("Unresolved latch path after replay");
        return path.Verdict == Violated;
    }

    private static ReplayResult Replay(Controller machine, CheckResult<Signal> result)
    {
        var state = machine.Initial;
        bool blocked = false, wrongReply = false, unsafeStart = false;
        List<MotorCommand> commands = [];
        foreach (var input in result.Trace)
        {
            var step = machine.Step(state, input);
            wrongReply |= !Correlated(state, input, step);
            unsafeStart |= blocked && step.Commands.Any(c => c.Motion == Motion.Start);
            commands.AddRange(step.Commands);
            if (input is Emergency) blocked = true;
            if (input is Reset && step.Accepted) blocked = false;
            state = step.State;
        }
        return new(state, wrongReply, unsafeStart, commands);
    }
}
