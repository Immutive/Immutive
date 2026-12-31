using CommandExamples;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static CommandChecks.Program;
using static Immutive.StateMachines.Verification.Verdict;
using Definition = Immutive.StateMachines.Transition<CommandExamples.Drive, CommandExamples.Signal, CommandExamples.MotorCommand>;

namespace CommandChecks;

internal static class DriveChecks
{
    private enum Fault { None, IgnoreIdleEmergency, IgnoreTicket, IgnoreStopTicket, IgnoreTrip, MissingStop }

    // As in #568, even a reply for an unissued ticket can arrive in this model.
    private static readonly Signal[] Events =
    [
        new StartRequested(1), new StartRequested(2), new Emergency(),
        new StartRequested(1, 1), new StartRequested(2, 1), new Reset(1),
        new Started(1), new Started(2), new Stopped(1), new Stopped(2)
    ];

    private static Definition Bounded(Fault fault, Drive? initial = null) =>
        new(initial ?? DriveControl.Rules.Initial, (s, e) =>
        {
            // Bound the experiment to two recorded trips. Ignored emergencies do not count.
            if (e is Emergency && s.Trip >= 2) return Decision<Drive, MotorCommand>.Reject("Trip bound");
            if (fault == Fault.IgnoreIdleEmergency && e is Emergency && s.Mode == Mode.Idle)
                return Decision<Drive, MotorCommand>.Reject("Ignored");
            if (fault == Fault.IgnoreTicket && e is Started) e = new Started(s.Ticket);
            if (fault == Fault.IgnoreStopTicket && e is Stopped) e = new Stopped(s.Ticket);
            if (fault == Fault.IgnoreTrip && e is Reset) e = new Reset(s.Trip);
            var r = DriveControl.Rules.Step(s, e);
            if (fault == Fault.MissingStop && s.Mode == Mode.Running && e is Emergency) return new(r.State);
            return r.Accepted ? new(r.State, r.Commands) : Decision<Drive, MotorCommand>.Reject(r.Error!);
        });

    private static bool Latched(Drive s) => s.Mode == Mode.Latched;

    internal static void Run()
    {
        var original = Bounded(Fault.None);
        foreach (var fault in Enum.GetValues<Fault>())
        {
            var rule = Bounded(fault);
            var model = rule.Explore(Events, maxStates: 64);
            Require(model.IsComplete && (fault != Fault.None || model.StateCount == 22 && model.TransitionCount == 220),
                "Incomplete drive model");
            var ids = model.EveryCommand((s, e, c) => c.Motion == Motion.Start
                ? e is StartRequested request && c.Ticket == request.Ticket && request.Trip == s.Trip
                : c.Ticket == s.Ticket);
            // A simulated reply can arrive even when no command was sent. Inspect the obligation
            // on the transition itself, within this experiment's bound of two recorded trips.
            var issuance = model.EveryStep((s, e, r) =>
                e is not Emergency || s.Trip >= 2 || s.Mode is not (Mode.Starting or Mode.Running) ||
                r.Accepted && r.State.Mode == Mode.Stopping &&
                r.Commands is [MotorCommand(Motion.Stop, var ticket)] && ticket == s.Ticket);
            Require(issuance.Verdict == (fault == Fault.MissingStop ? Violated : Satisfied),
                $"Stop command obligation: {fault}");
            if (issuance.Verdict == Violated)
            {
                Require(issuance.Trace is [StartRequested { Ticket: 1 }, Started { Ticket: 1 }, Emergency],
                    "Missing stop witness");
                Replay(original, rule, issuance.Trace, fault.ToString());
            }
            var replies = model.EveryStep((s, e, r) => !r.Accepted ||
                (e is not Started start || start.Ticket == s.Ticket) &&
                (e is not Stopped stop || stop.Ticket == s.Ticket) &&
                (e is not Reset reset || reset.Trip == s.Trip));
            Require(ids.Verdict == Satisfied && replies.Verdict ==
                (fault is Fault.IgnoreTicket or Fault.IgnoreStopTicket or Fault.IgnoreTrip ? Violated : Satisfied),
                $"Unexpected command or response correlation: {fault}");
            if (replies.Verdict == Violated) Replay(original, rule, replies.Trace, fault.ToString());

            // Ignoring refused emergencies merges two histories with different obligations.
            CheckResult<Signal> Inhibition(bool includeRefusals) =>
                rule.Explore(Events, initialMemory: false, remember: (blocked, e, step) =>
                    e is Emergency && (includeRefusals || step.Accepted) ||
                    blocked && !(e is Reset && step.Accepted), maxStates: 128)
                .EveryCommand((before, _, c) => !before.Memory || c.Motion != Motion.Start);
            var safety = Inhibition(true);
            Require(Inhibition(false).Verdict == Satisfied &&
                safety.Verdict == (fault == Fault.IgnoreIdleEmergency ? Violated : Satisfied), $"Inhibition: {fault}");
            if (safety.Verdict == Violated)
            {
                Require(safety.Trace is [Emergency, StartRequested { Ticket: 1 }], "Missing emergency witness");
                Replay(original, rule, safety.Trace, fault.ToString());
            }

            var path = model.CanReachFromEveryState(Latched);
            Require(path.Verdict == (fault is Fault.IgnoreIdleEmergency or Fault.IgnoreTrip ? Violated : Satisfied),
                $"Latch path: {fault}");
            if (path.Verdict == Violated)
            {
                var stuck = rule.Start();
                var control = original.Start();
                foreach (var e in path.Trace)
                {
                    stuck.Handle(e);
                    control.Handle(e);
                }
                Require(Bounded(fault, stuck.Current.State).Explore(Events, 64).CanReach(Latched).Verdict == Violated &&
                    Bounded(Fault.None, control.Current.State).Explore(Events, 64).CanReach(Latched).Verdict == Satisfied,
                    $"Unreproducible latch failure: {fault}");
            }
        }
        Console.WriteLine("#568 drive faults: 4/4, plus missing stop after start confirmation");
        DelayedApplication();
    }

    // Replay the two application orders in a separate, deliberately small receiver.
    // The transition has no control over the order in which callers use their commands.
    private static void DelayedApplication()
    {
        var machine = DriveControl.Rules.Start();
        var start = machine.Handle(new StartRequested(1));
        var stop = machine.Handle(new Emergency());
        Require(start.Commands is [MotorCommand(Motion.Start, 1)] && stop.Commands is [MotorCommand(Motion.Stop, 1)] &&
            machine.Current.State.Mode == Mode.Stopping && start.Version < stop.Version, "Expected overlapping work");

        static int Active(bool cutoff, params MotorCommand[] commands)
        {
            int stoppedThrough = 0, active = 0;
            foreach (var command in commands)
            {
                if (command.Motion == Motion.Stop)
                {
                    stoppedThrough = Math.Max(stoppedThrough, command.Ticket);
                    active = 0;
                }
                else if (!cutoff || command.Ticket > stoppedThrough) active = command.Ticket;
            }
            return active;
        }

        var first = start.Commands.Single();
        var second = stop.Commands.Single();
        Require(Active(true, first) == 1 && Active(true, first, second) == 0 &&
            Active(false, second, first) == 1 && Active(true, second, first) == 0, "Receiver cutoff");
        var latched = machine.Handle(new Stopped(1));
        var late = machine.Handle(new Started(1));
        Require(latched.State.Mode == Mode.Latched && !late.Accepted && late.Version == latched.Version,
            "A delayed reply undid the stop");
        Console.WriteLine("Stop then old start: active without a receiver cutoff. Before stop application, start can still run.");
    }
}
